namespace KeyTime.Core;

public enum InputEventKind
{
    Key,
    MouseButton,
    WheelVertical,
    WheelHorizontal,
}

/// <summary>Normalized input event produced by a platform input backend.</summary>
/// <remarks>Wheel delta is expressed in Windows-style units where 120 equals one notch.</remarks>
public readonly record struct RawInputEvent(InputEventKind Kind, string Name, int Delta = 0);

/// <summary>Platform input capture (Windows low-level hooks, Linux evdev, macOS CGEventTap).</summary>
public interface IInputSource : IDisposable
{
    bool Start(Action<RawInputEvent> onInput, Action<string> log);
    string Status { get; }
}

/// <summary>Platform idle/lock/display-power state used by the collector timer.</summary>
public interface ISystemStateProvider
{
    bool IsLocked();
    bool IsDisplayOn();
}