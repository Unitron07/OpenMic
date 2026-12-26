using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OpenMic
{
    enum Link { Unknown, Bluetooth, Usb, Jack, Display, WiFi }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology
    {
        int GetConnectorCount();
        IConnector GetConnector(int index);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        int GetConnectorType();
        int GetDataFlow();
        void ConnectTo(IConnector other);
        void Disconnect();
        int IsConnected();
        IConnector GetConnectedTo();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetConnectorIdConnectedTo();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetDeviceIdConnectedTo();
    }

    [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPart
    {
        void GetName();
        void GetLocalId();
        void GetGlobalId();
        void GetPartType();
        void GetSubType();
        void GetControlInterfaceCount();
        void GetControlInterface();
        void EnumPartsIncoming();
        void EnumPartsOutgoing();
        void GetTopologyObject();
        [return: MarshalAs(UnmanagedType.IUnknown)] object Activate(int clsCtx, ref Guid iid);
    }

    #pragma warning disable 649 // filled in by Windows
    struct JackDescription { public int Channels, Color, ConnectionType, GeoLocation, GenLocation, PortConnection, IsConnected; }
    #pragma warning restore 649

    [ComImport, Guid("4509F757-2D46-4637-8E62-CE7DB944F57B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsJackDescription
    {
        int GetJackCount();
        JackDescription GetJackDescription(int index);
    }

    struct KsProperty { public Guid Set; public int Id, Flags; }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControl
    {
        int KsProperty(ref KsProperty property, int size, IntPtr data, int dataSize);
    }

    /// <summary>How an output is connected, and what can be done with Bluetooth ones.</summary>
    static class Connections
    {
        static readonly Dictionary<string, Link> links = new Dictionary<string, Link>();
        static readonly Dictionary<string, string> addresses = new Dictionary<string, string>();

        static IMMDeviceEnumerator Devices() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); }

        static IConnector Connector(string id)
        {
            Guid iid = typeof(IDeviceTopology).GUID;
            return ((IDeviceTopology)Devices().GetDevice(id).Activate(ref iid, 23, IntPtr.Zero)).GetConnector(0);
        }

        public static Link Of(AudioDevice d)
        {
            if (d.Bus == "BTHENUM" || d.Bus == "BTHHFENUM") return Link.Bluetooth;
            if (d.Bus == "USB") return Link.Usb;
            if (d.Shape == 9) return Link.Display;
            Link link;
            if (links.TryGetValue(d.Id, out link)) return link;
            return links[d.Id] = HasJack(d.Id) ? Link.Jack : Link.Unknown;
        }

        /// <summary>Tells a socket from speakers that are built in.</summary>
        static bool HasJack(string id)
        {
            try
            {
                Guid iid = typeof(IKsJackDescription).GUID;
                IKsJackDescription jacks = (IKsJackDescription)((IPart)Connector(id).GetConnectedTo()).Activate(23, ref iid);
                if (jacks.GetJackCount() == 0) return false;
                JackDescription j = jacks.GetJackDescription(0);
                bool analog = j.ConnectionType == 1 || j.ConnectionType == 2 || j.ConnectionType == 7 || j.ConnectionType == 11;
                return analog && j.PortConnection != 1;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        /// <summary>The Bluetooth address behind an output, or null.</summary>
        static string Address(string id)
        {
            string address;
            if (addresses.TryGetValue(id, out address)) return address;
            try { address = AddressIn(Connector(id).GetDeviceIdConnectedTo()); }
            catch (COMException) { return null; }
            return addresses[id] = address;
        }

        public static string AddressIn(string path)
        {
            Match m = Regex.Match(path ?? "", "&([0-9a-f]{12})_c", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        /// <returns>Percent, or null if the device does not say.</returns>
        public static int? Battery(string id)
        {
            string address = Address(id);
            if (address == null) return null;
            const int present = 0x100, byEnumerator = 1;
            int length;
            if (CM_Get_Device_ID_List_Size(out length, "BTHENUM", byEnumerator | present) != 0 || length < 2) return null;
            char[] all = new char[length];
            if (CM_Get_Device_ID_List("BTHENUM", all, length, byEnumerator | present) != 0) return null;
            foreach (string node in new string(all).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int handle, type, size = 1;
                byte percent;
                if (node.IndexOf(address, StringComparison.OrdinalIgnoreCase) < 0 || CM_Locate_DevNode(out handle, node, 0) != 0) continue;
                PropertyKey key = new PropertyKey();
                key.FormatId = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
                key.PropertyId = 2;
                if (CM_Get_DevNode_Property(handle, ref key, out type, out percent, ref size, 0) == 0 && percent <= 100) return percent;
            }
            return null;
        }

        /// <summary>Disconnects a Bluetooth device completely. Can take a few seconds.</summary>
        /// <returns>False if nothing accepted it.</returns>
        public static bool Disconnect(string id)
        {
            string address = Address(id);
            // Sound first, so that Windows does not connect it again. That alone leaves the device connected, though.
            bool sound = Bluetooth(address, 1);
            return CutLink(address) || sound;
        }

        static bool CutLink(string address)
        {
            if (address == null) return false;
            long number = Convert.ToInt64(address, 16);
            int size = 4, returned;
            IntPtr radio, search = BluetoothFindFirstRadio(ref size, out radio);
            if (search == IntPtr.Zero) return false;
            bool done = false;
            do
            {
                const int disconnectDevice = 0x41000C;
                done |= DeviceIoControl(radio, disconnectDevice, ref number, 8, IntPtr.Zero, 0, out returned, IntPtr.Zero);
                CloseHandle(radio);
            }
            while (BluetoothFindNextRadio(search, out radio));
            BluetoothFindRadioClose(search);
            return done;
        }

        static bool Bluetooth(string address, int request)
        {
            if (address == null) return false;
            bool done = false;
            for (int flow = 0; flow < 2; flow++)
                foreach (AudioDevice d in Wasapi.List(flow))
                {
                    try
                    {
                        if (!d.Bus.StartsWith("BTH")) continue;
                        string driver = Connector(d.Id).GetDeviceIdConnectedTo();
                        if (AddressIn(driver) != address) continue;
                        Guid iid = typeof(IKsControl).GUID;
                        IKsControl control = (IKsControl)Devices().GetDevice(driver).Activate(ref iid, 23, IntPtr.Zero);
                        KsProperty p = new KsProperty();
                        p.Set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
                        p.Id = request;
                        p.Flags = 1;
                        control.KsProperty(ref p, Marshal.SizeOf(p), IntPtr.Zero, 0);
                        done = true;
                    }
                    catch (COMException) { } // already gone with the previous one
                    catch (InvalidCastException) { }
                }
            return done;
        }

        [DllImport("bthprops.cpl")] static extern IntPtr BluetoothFindFirstRadio(ref int size, out IntPtr radio);
        [DllImport("bthprops.cpl")] static extern bool BluetoothFindNextRadio(IntPtr search, out IntPtr radio);
        [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr search);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr device, int code, ref long input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")] static extern int CM_Get_Device_ID_List_Size(out int length, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")] static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, int length, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")] static extern int CM_Locate_DevNode(out int handle, string id, int flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")] static extern int CM_Get_DevNode_Property(int handle, ref PropertyKey key, out int type, out byte value, ref int size, int flags);
    }
}
