#!/usr/bin/env bash
set -uo pipefail

EXE="${1:-./publish/aot/KeyTime}"
EXE="$(cd "$(dirname "$EXE")" && pwd)/$(basename "$EXE")"
TEST_HOME="$(mktemp -d "${TMPDIR:-/tmp}/keytime-smoke.XXXXXX")"
DAEMON_PID=""
PASS=0
FAIL=0

cleanup() {
    if [ -n "$DAEMON_PID" ] && kill -0 "$DAEMON_PID" 2>/dev/null; then
        "$EXE" --stop --data-dir "$TEST_HOME" >/dev/null 2>&1 || true
        sleep 0.3
        kill "$DAEMON_PID" 2>/dev/null || true
    fi
    rm -rf "$TEST_HOME"
}
trap cleanup EXIT

check() {
    if [ "$1" = "1" ]; then
        PASS=$((PASS + 1))
        echo "  [PASS] $2"
    else
        FAIL=$((FAIL + 1))
        echo "  [FAIL] $2"
    fi
}

echo "== 1. CLI basics =="
VERSION="$("$EXE" --version | tr -d '\r')"
check "$([ "$VERSION" = "KeyTime 1.0.0" ] && echo 1 || echo 0)" "--version prints KeyTime 1.0.0 (got: $VERSION)"

HELP="$("$EXE" --help)"
check "$(printf '%s' "$HELP" | grep -q -- '--daemon' && echo 1 || echo 0)" "--help lists --daemon"
check "$(printf '%s' "$HELP" | grep -q -- '--export' && echo 1 || echo 0)" "--help lists --export"

echo "== 2. Snapshot =="
LINES="$("$EXE" --once --data-dir "$TEST_HOME" --width 100 --height 30 | wc -l | tr -d ' ')"
check "$([ "$LINES" = "30" ] && echo 1 || echo 0)" "100x30 snapshot has 30 lines (got $LINES)"
SNAP="$("$EXE" --once --data-dir "$TEST_HOME" --width 100 --height 30)"
check "$(printf '%s' "$SNAP" | grep -q '键盘按键' && echo 1 || echo 0)" "snapshot renders overview cards"

echo "== 3. Daemon, simulated input, timer, persistence =="
export KEYTIME_TEST_API=1 KEYTIME_TEST_UNLOCKED=1 KEYTIME_TEST_ISOLATE=1 KEYTIME_COUNT_INJECTED=1
"$EXE" --daemon --data-dir "$TEST_HOME" >/dev/null 2>&1 &
DAEMON_PID=$!

STARTED=0
for ((i = 0; i < 80; i++)); do
    if "$EXE" --status --data-dir "$TEST_HOME" 2>/dev/null | grep -q '后台采集：运行中'; then
        STARTED=1
        break
    fi
    sleep 0.1
done
check "$STARTED" "daemon starts and answers IPC status"

LOG1="$TEST_HOME/daemon.log"
if [ -f "$LOG1" ] && grep -q 'daemon starting' "$LOG1"; then HAS_START=1; else HAS_START=0; fi
check "$HAS_START" "daemon writes daemon.log startup line"

for cmd in \
    "SIMULATE KEY 65 20" \
    "SIMULATE KEY 32 12" \
    "SIMULATE KEY 13 5" \
    "SIMULATE MOUSE left 26" \
    "SIMULATE MOUSE right 7" \
    "SIMULATE MOUSE middle 3" \
    "SIMULATE MOUSE x1 2" \
    "SIMULATE MOUSE x2 1" \
    "SIMULATE WHEEL v 120 15" \
    "SIMULATE WHEEL v -120 6" \
    "SIMULATE WHEEL v 30 4" \
    "SIMULATE WHEEL v 60 1" \
    "SIMULATE WHEEL v -120 1" \
    "SIMULATE WHEEL h 120 3" \
    "SIMULATE WHEEL h -120 1"; do
    OUT="$("$EXE" --data-dir "$TEST_HOME" --simulate "$cmd" 2>&1 | tr -d '\r')"
    if [ "$OUT" != "OK" ]; then
        echo "  simulate failed: $cmd => $OUT"
        FAIL=$((FAIL + 1))
    fi
done
check 1 "IPC SIMULATE commands accepted"

sleep 3.3
DATA_FILE="$TEST_HOME/data/$(date +%Y-%m-%d).json"
if [ -f "$DATA_FILE" ]; then HAS_DATA=1; else HAS_DATA=0; fi
check "$HAS_DATA" "daily JSON was flushed to disk"

if [ "$HAS_DATA" = "1" ]; then
    check "$(grep -q '"A": 20' "$DATA_FILE" && echo 1 || echo 0)" "keyboard A count persisted"
    check "$(grep -q '"Space": 12' "$DATA_FILE" && echo 1 || echo 0)" "keyboard Space count persisted"
    check "$(grep -q '"Left": 26' "$DATA_FILE" && echo 1 || echo 0)" "mouse Left count persisted"
    check "$(grep -q '"X2": 1' "$DATA_FILE" && echo 1 || echo 0)" "mouse X2 count persisted"
    check "$(grep -q '"Up": 16' "$DATA_FILE" && echo 1 || echo 0)" "wheel Up notches persisted"
    check "$(grep -q '"Down": 7' "$DATA_FILE" && echo 1 || echo 0)" "wheel Down notches persisted"
    check "$(grep -q '"Right": 3' "$DATA_FILE" && echo 1 || echo 0)" "wheel Right notches persisted"
    check "$(grep -q '"screenOnSeconds": [1-9]' "$DATA_FILE" && echo 1 || echo 0)" "screenOnSeconds accumulates"
    check "$(grep -q '"activeSeconds": [1-9]' "$DATA_FILE" && echo 1 || echo 0)" "activeSeconds accumulates"
else
    FAIL=$((FAIL + 5))
fi

echo "== 4. Export and stop =="
CSV_PATH="$TEST_HOME/exports/smoke.csv"
"$EXE" --export csv --data-dir "$TEST_HOME" --out "$CSV_PATH" >/dev/null 2>&1
EXPORT_RC=$?
if [ $EXPORT_RC -eq 0 ] && [ -f "$CSV_PATH" ] && grep -q ',keyboard,A,20' "$CSV_PATH" && grep -q ',mouse_button,Left,26' "$CSV_PATH"; then
    check 1 "CSV export contains expected rows"
else
    check 0 "CSV export contains expected rows"
fi

STOP_OUT="$("$EXE" --stop --data-dir "$TEST_HOME" 2>&1)"
if printf '%s' "$STOP_OUT" | grep -q '已停止'; then
    check 1 "--stop stops the daemon"
else
    check 0 "--stop stops the daemon"
    echo "STOP_OUT: $STOP_OUT"
    echo "---- daemon.log ----"
    cat "$LOG1" 2>/dev/null || true
    echo "--------------------"
fi
sleep 0.4
if [ -f "$LOG1" ] && grep -q 'daemon stopped' "$LOG1"; then STOPPED_LOG=1; else STOPPED_LOG=0; fi
check "$STOPPED_LOG" "daemon log records clean stop"

echo ""
echo "RESULT: passed=$PASS failed=$FAIL"
if [ "$FAIL" -gt 0 ]; then exit 1; fi
exit 0