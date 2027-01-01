using WpfApp4.Modules.C128.Services;
using WpfApp4.Modules.C128.ViewModels;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.C128;

public sealed class C128Module : MachineModuleBase
{
    public const string ModuleId = "c128";

    public C128Module()
        : base(new MachinePresentation(ModuleId, "Nav_C128", Order: 69, Glyph: "\uE765",
                BadgeCaption: "128", BadgeBackground: "#41424B", BadgeForeground: "#FFFFFF"),
            typeof(C128EmulatorSession), typeof(C128ViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorProfileSelector),
            typeof(IEmulatorStateController), typeof(IEmulatorDebuggerController),
            typeof(IEmulatorCaptureController), typeof(IEmulatorVideoConnection), typeof(IEmulatorJoystickController),
            typeof(IEmulatorOnScreenKeyboard), typeof(IEmulatorCartridgeController),
            typeof(IEmulatorDiskDrives), typeof(IEmulatorPrinterController),
            typeof(IEmulatorPrinterNotifications), typeof(IPrinterExpansionHost), typeof(IEmulatorSerialHost))
    {
    }

    public override string Name => "Commodore 128";
}
