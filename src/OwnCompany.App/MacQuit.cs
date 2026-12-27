using System.Runtime.InteropServices;

namespace OwnCompany.App;

/// <summary>Tells a Cmd+Q from the Mac logging out, Avalonia raises the same event for both.</summary>
internal static class MacQuit
{
    private const string _objC = "/usr/lib/libobjc.dylib";
    private const uint _why = 0x7768793F;

    /// <summary>Only a logout, restart or shutdown says why it wants us to quit.</summary>
    public static bool IsLoggingOut()
    {
        IntPtr _manager = _send(objc_getClass("NSAppleEventManager"), sel_registerName("sharedAppleEventManager"));
        IntPtr _event = _send(_manager, sel_registerName("currentAppleEvent"));
        return _ask(_event, sel_registerName("paramDescriptorForKeyword:"), _why) != IntPtr.Zero
            || _ask(_event, sel_registerName("attributeDescriptorForKeyword:"), _why) != IntPtr.Zero;
    }

    [DllImport(_objC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(_objC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(_objC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr _send(IntPtr target, IntPtr selector);

    [DllImport(_objC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr _ask(IntPtr target, IntPtr selector, uint keyword);
}
