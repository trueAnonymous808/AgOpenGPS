using System;
using System.Runtime.InteropServices;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// The C interface of isoshim.dll (SharpIsoTerm, native/isoshim.h, version 6): a virtual terminal whose CAN frames
    /// are carried by the caller, and whose screen leaves as a draw list. Everything but isoshim_receive belongs to the
    /// one thread that calls isoshim_step (<see cref="IsobusTerminal"/>).
    /// </summary>
    internal static class IsoShim
    {
        private const string Dll = "isoshim.dll";
        private const CallingConvention C = CallingConvention.Cdecl;

        public const int Released = 0, Pressed = 1, Held = 2, Aborted = 3;
        /// <summary>The event that tells the address the terminal has on the bus.</summary>
        public const int ServerAddress = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct Config
        {
            public uint Identity;
            public ushort Manufacturer, MaskWidth, MaskHeight;
            public byte FunctionInstance, PreferredAddress, KeyWidth, KeyHeight, PhysicalKeys, VirtualKeys, NavigationKeys, Version;
            public byte SmallFonts, LargeFonts, PacketsPerCts, Reserved0, Reserved1, Reserved2;
        }

        [UnmanagedFunctionPointer(C)] public delegate void SendFn(int channel, uint id, IntPtr data, int len, int extended);
        [UnmanagedFunctionPointer(C)] public delegate void EventFn(int terminal, int kind, int a, int b);
        [UnmanagedFunctionPointer(C)] public delegate void MessageFn(int terminal, IntPtr json, int len);
        [UnmanagedFunctionPointer(C)] public delegate void ImageFn(int terminal, uint id, int width, int height, IntPtr rgba);
        [UnmanagedFunctionPointer(C)] public delegate int SaveFn(ulong name, IntPtr label, int labelLen, IntPtr data, int len, int append);
        [UnmanagedFunctionPointer(C)] public delegate int LoadFn(ulong name, IntPtr label, int labelLen);
        [UnmanagedFunctionPointer(C)] public delegate void ListFn(ulong name, int labelLen);
        [UnmanagedFunctionPointer(C)] public delegate int RemoveFn(ulong name, IntPtr label, int labelLen);

        /// <summary>The library copies it as it starts; the delegates have to live as long as the terminal runs.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Host
        {
            public SendFn Send;
            public EventFn Event;
            public MessageFn Message;
            public ImageFn Image;
            public SaveFn Save;
            public LoadFn Load;
            public ListFn List;
            public RemoveFn Remove;
        }

        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_version();
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_vt_start(ref Config configs, int count, ref Host host);
        [DllImport(Dll, CallingConvention = C)] public static extern void isoshim_step();
        [DllImport(Dll, CallingConvention = C)] public static extern void isoshim_stop();
        [DllImport(Dll, CallingConvention = C)] public static extern void isoshim_receive(int channel, uint id, byte[] data, int len, int extended);
        [DllImport(Dll, CallingConvention = C)] public static extern void isoshim_reply(byte[] data, int len);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_soft_key(int terminal, ushort objectId, int state);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_button(int terminal, ushort objectId, int state);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_activate(int terminal, ulong name);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_select(int terminal, ushort objectId, int open);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_set_number(int terminal, ushort objectId, uint value);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_set_string(int terminal, ushort objectId, byte[] utf8, int len);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_escape(int terminal);
        [DllImport(Dll, CallingConvention = C)] public static extern int isoshim_link_up();
    }
}
