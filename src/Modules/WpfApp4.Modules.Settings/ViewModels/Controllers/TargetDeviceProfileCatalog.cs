using WpfApp4.Services;

namespace WpfApp4.ViewModels.Controllers;

/// <summary>
/// Built-in emulated target device profiles that physical controllers can be mapped onto.
/// </summary>
public static class TargetDeviceProfileCatalog
{
    public const string DefaultTargetId = "joystick-1btn";

    public static IReadOnlyList<TargetDeviceProfile> All { get; } =
    [
        new(
            Id: "joystick-1btn",
            DisplayName: "Joystick + Fire (Atari / C64 / Kempston / Amstrad)",
            Subtitle: "Classic 8-bit 4-way digital joystick + Fire & Autofire",
            Controls:
            [
                new("Up", "Up", "DPadUp"),
                new("Down", "Down", "DPadDown"),
                new("Left", "Left", "DPadLeft"),
                new("Right", "Right", "DPadRight"),
                new("Fire", "Fire", "A"),
                new("Autofire", "Autofire", "X")
            ]),

        new(
            Id: "paddle",
            DisplayName: "Paddle (Apple II / Atari 2600 / Pong / C64)",
            Subtitle: "Two analog axes, digital nudge + Fire button",
            Controls:
            [
                new("PaddleAxis", "Paddle Dial (Analog Axis)", "LStickX", IsAnalogAxis: true),
                new("PaddleAxisY", "Second Paddle (Analog Axis)", "LStickY", IsAnalogAxis: true),
                new("PaddleLeft", "Turn Left (Digital)", "LT"),
                new("PaddleRight", "Turn Right (Digital)", "RT"),
                new("Fire", "Paddle Fire", "A")
            ]),

        new(
            Id: "nes",
            DisplayName: "NES / Famicom Controller",
            Subtitle: "8-bit Nintendo D-Pad, A, B, Select & Start",
            Controls:
            [
                new("Up", "D-Pad Up", "DPadUp"),
                new("Down", "D-Pad Down", "DPadDown"),
                new("Left", "D-Pad Left", "DPadLeft"),
                new("Right", "D-Pad Right", "DPadRight"),
                new("A", "Button A", "A"),
                new("B", "Button B", "B"),
                new("Select", "Select", "Back"),
                new("Start", "Start", "Start")
            ]),

        new(
            Id: "joystick-2btn",
            DisplayName: "2-Button Joystick (Amiga / MSX / Master System)",
            Subtitle: "4-way digital stick with independent Fire 1 & Fire 2",
            Controls:
            [
                new("Up", "Up", "DPadUp"),
                new("Down", "Down", "DPadDown"),
                new("Left", "Left", "DPadLeft"),
                new("Right", "Right", "DPadRight"),
                new("Fire1", "Fire 1 (Primary)", "A"),
                new("Fire2", "Fire 2 (Secondary)", "B")
            ]),

        new(
            Id: "snes",
            DisplayName: "SNES Controller",
            Subtitle: "16-bit Nintendo D-Pad, A/B/X/Y, L/R, Select & Start",
            Controls:
            [
                new("Up", "D-Pad Up", "DPadUp"),
                new("Down", "D-Pad Down", "DPadDown"),
                new("Left", "D-Pad Left", "DPadLeft"),
                new("Right", "D-Pad Right", "DPadRight"),
                new("A", "Button A", "B"),
                new("B", "Button B", "A"),
                new("X", "Button X", "Y"),
                new("Y", "Button Y", "X"),
                new("L", "Shoulder L", "LB"),
                new("R", "Shoulder R", "RB"),
                new("Select", "Select", "Back"),
                new("Start", "Start", "Start")
            ]),

        new(
            Id: "megadrive-6btn",
            DisplayName: "Sega Mega Drive / Genesis (6-Button)",
            Subtitle: "D-Pad, A/B/C/X/Y/Z, Start & Mode",
            Controls:
            [
                new("Up", "D-Pad Up", "DPadUp"),
                new("Down", "D-Pad Down", "DPadDown"),
                new("Left", "D-Pad Left", "DPadLeft"),
                new("Right", "D-Pad Right", "DPadRight"),
                new("A", "Button A", "X"),
                new("B", "Button B", "A"),
                new("C", "Button C", "B"),
                new("X", "Button X", "LB"),
                new("Y", "Button Y", "Y"),
                new("Z", "Button Z", "RB"),
                new("Start", "Start", "Start"),
                new("Mode", "Mode", "Back")
            ]),

        new(
            Id: "arcade-6btn",
            DisplayName: "Arcade / Fightstick (6-Button)",
            Subtitle: "8-way stick, 6 action buttons, Coin & Start",
            Controls:
            [
                new("Up", "Stick Up", "DPadUp"),
                new("Down", "Stick Down", "DPadDown"),
                new("Left", "Stick Left", "DPadLeft"),
                new("Right", "Stick Right", "DPadRight"),
                new("Button1", "Action 1 (LP)", "X"),
                new("Button2", "Action 2 (MP)", "Y"),
                new("Button3", "Action 3 (HP)", "RB"),
                new("Button4", "Action 4 (LK)", "A"),
                new("Button5", "Action 5 (MK)", "B"),
                new("Button6", "Action 6 (HK)", "LB"),
                new("Coin", "Insert Coin", "Back"),
                new("Start", "Player Start", "Start")
            ]),

        new(
            Id: "mouse-trackball",
            DisplayName: "Mouse / Trackball (Amiga / Atari ST / C64 1351)",
            Subtitle: "Dual analog X/Y pointer axes + Left/Right/Middle clicks",
            Controls:
            [
                new("AxisX", "Pointer X Axis (Analog)", "LStickX", IsAnalogAxis: true),
                new("AxisY", "Pointer Y Axis (Analog)", "LStickY", IsAnalogAxis: true),
                new("LeftClick", "Left Mouse Button", "A"),
                new("RightClick", "Right Mouse Button", "B"),
                new("MiddleClick", "Middle Mouse Button", "L3"),
                new("SlowMode", "Precision / Slow Speed", "LT")
            ])
    ];

    public static TargetDeviceProfile FindOrDefault(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
