using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GpuIcon
{
    // Enumerates the GPUs via DXGI so the WMI counter instances (which only carry
    // a "luid_0x..._0x..." adapter id) can be matched to a readable adapter name.
    class GpuAdapter
    {
        public string Name;
        public string LuidTag; // e.g. "luid_0x00000000_0x0000D1A5", as used in counter instance names
    }

    static class GpuAdapters
    {
        public static List<GpuAdapter> Enumerate()
        {
            var result = new List<GpuAdapter>();
            Guid iid = typeof(IDXGIFactory1).GUID;
            IDXGIFactory1 factory;
            if (CreateDXGIFactory1(ref iid, out factory) != 0 || factory == null)
            {
                return result;
            }
            try
            {
                for (uint i = 0; ; i++)
                {
                    IDXGIAdapter1 adapter;
                    if (factory.EnumAdapters1(i, out adapter) != 0 || adapter == null)
                    {
                        break; // DXGI_ERROR_NOT_FOUND: no more adapters
                    }
                    try
                    {
                        DXGI_ADAPTER_DESC1 desc;
                        if (adapter.GetDesc1(out desc) != 0)
                        {
                            continue;
                        }
                        if ((desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0)
                        {
                            continue; // skip "Microsoft Basic Render Driver"
                        }
                        result.Add(new GpuAdapter
                        {
                            Name = (desc.Description ?? "").Trim(),
                            LuidTag = String.Format("luid_0x{0:X8}_0x{1:X8}", (uint)desc.LuidHigh, desc.LuidLow),
                        });
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(adapter);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
            return result;
        }

        const uint DXGI_ADAPTER_FLAG_SOFTWARE = 2;

        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 factory);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DXGI_ADAPTER_DESC1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public UIntPtr DedicatedVideoMemory;
            public UIntPtr DedicatedSystemMemory;
            public UIntPtr SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        // Vtable order matters; methods that are never called are placeholders.
        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            void SetPrivateData();
            void SetPrivateDataInterface();
            void GetPrivateData();
            void GetParent();
            void EnumAdapters();
            void MakeWindowAssociation();
            void GetWindowAssociation();
            void CreateSwapChain();
            void CreateSoftwareAdapter();
            [PreserveSig]
            int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1 adapter);
            void IsCurrent();
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            void SetPrivateData();
            void SetPrivateDataInterface();
            void GetPrivateData();
            void GetParent();
            void EnumOutputs();
            void GetDesc();
            void CheckInterfaceSupport();
            [PreserveSig]
            int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
        }
    }
}
