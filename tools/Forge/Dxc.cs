using System.Runtime.InteropServices;
using System.Text;

namespace Rose.Forge;

/// <summary>
/// Minimal direct binding to DXC's IDxcCompiler3 (libdxcompiler from the Vortice.Dxc.Native package).
/// Hand-rolled because managed wrappers marshal arguments as UTF-16, while DXC on Linux and macOS
/// expects wchar_t, which is 32-bit there. Covers exactly what Forge needs: compile, read the
/// object or the error text.
/// </summary>
internal static unsafe class Dxc
{
    private static readonly Guid ClsidCompiler = new("73e22d93-e6ce-47f3-b5bf-f0664f39c1b0");
    private static readonly Guid IidCompiler3 = new("228b4687-5a6a-4730-900c-9702b2203f54");
    private static readonly Guid IidResult = new("58346cda-dde7-4497-9461-6f87af5e0659");
    private static readonly Guid ClsidUtils = new("6245d6af-66e0-48fd-80b4-4d271796748c");
    private static readonly Guid IidUtils = new("4605c4cb-2019-492a-ada4-65f20bb7d67f");

    // vtable slots (IUnknown is 0..2)
    private const int Release = 2;
    private const int Compiler3Compile = 3;
    private const int ResultGetStatus = 3;
    private const int ResultGetResult = 4;
    private const int ResultGetErrorBuffer = 5;
    private const int BlobGetPointer = 3;
    private const int BlobGetSize = 4;
    private const int UtilsCreateDefaultIncludeHandler = 9;

    private static nint _library;
    private static delegate* unmanaged<Guid*, Guid*, void**, int> _create;

    private static void EnsureLoaded()
    {
        if (_create != null) return;
        _library = NativeTools.LoadDxc();
        _create = (delegate* unmanaged<Guid*, Guid*, void**, int>)NativeLibrary.GetExport(_library, "DxcCreateInstance");
    }

    private static void** VTable(void* com) => *(void***)com;
    private static void ReleaseCom(void* com)
    {
        if (com != null) ((delegate* unmanaged<void*, uint>)VTable(com)[Release])(com);
    }

    /// <summary>
    /// Compile HLSL source with the given DXC command-line arguments. The first argument should be the
    /// source path, so diagnostics name the real file and #include resolves relative to it (DXC's
    /// default include handler, plus any -I directories). Throws with DXC's diagnostics on failure.
    /// </summary>
    public static byte[] Compile(ReadOnlySpan<byte> sourceUtf8, IReadOnlyList<string> arguments)
    {
        EnsureLoaded();
        var wide = OperatingSystem.IsWindows() ? Encoding.Unicode : Encoding.UTF32;
        var argMem = new nint[arguments.Count];
        void* compiler = null, result = null, blob = null, errors = null, utils = null, includes = null;
        try
        {
            for (var i = 0; i < arguments.Count; i++)
            {
                var bytes = wide.GetBytes(arguments[i] + "\0");
                argMem[i] = Marshal.AllocHGlobal(bytes.Length);
                Marshal.Copy(bytes, 0, argMem[i], bytes.Length);
            }

            Guid clsid = ClsidCompiler, iid = IidCompiler3, riid = IidResult;
            Check(_create(&clsid, &iid, &compiler), "DxcCreateInstance");
            Guid clsidUtils = ClsidUtils, iidUtils = IidUtils;
            Check(_create(&clsidUtils, &iidUtils, &utils), "DxcCreateInstance(DxcUtils)");
            Check(((delegate* unmanaged<void*, void**, int>)VTable(utils)[UtilsCreateDefaultIncludeHandler])(utils, &includes), "IDxcUtils::CreateDefaultIncludeHandler");

            fixed (byte* src = sourceUtf8)
            fixed (nint* args = argMem)
            {
                // DxcBuffer { const void* Ptr; size_t Size; UINT Encoding (DXC_CP_UTF8 = 65001) }
                var buffer = stackalloc nint[3];
                buffer[0] = (nint)src;
                buffer[1] = sourceUtf8.Length;
                buffer[2] = 65001;
                var compile = (delegate* unmanaged<void*, void*, nint*, uint, void*, Guid*, void**, int>)VTable(compiler)[Compiler3Compile];
                Check(compile(compiler, buffer, args, (uint)argMem.Length, includes, &riid, &result), "IDxcCompiler3::Compile");
            }

            int status;
            Check(((delegate* unmanaged<void*, int*, int>)VTable(result)[ResultGetStatus])(result, &status), "IDxcResult::GetStatus");
            if (status < 0)
            {
                ((delegate* unmanaged<void*, void**, int>)VTable(result)[ResultGetErrorBuffer])(result, &errors);
                var text = errors == null ? "" : Encoding.UTF8.GetString(BlobSpan(errors)).TrimEnd('\0', '\n');
                throw new InvalidDataException(text.Length > 0 ? text : $"DXC failed with 0x{status:X8}");
            }
            Check(((delegate* unmanaged<void*, void**, int>)VTable(result)[ResultGetResult])(result, &blob), "IDxcResult::GetResult");
            return BlobSpan(blob).ToArray();
        }
        finally
        {
            ReleaseCom(errors);
            ReleaseCom(blob);
            ReleaseCom(result);
            ReleaseCom(compiler);
            ReleaseCom(includes);
            ReleaseCom(utils);
            foreach (var p in argMem) if (p != 0) Marshal.FreeHGlobal(p);
        }
    }

    private static ReadOnlySpan<byte> BlobSpan(void* blob)
    {
        var vt = VTable(blob);
        var ptr = ((delegate* unmanaged<void*, void*>)vt[BlobGetPointer])(blob);
        var size = ((delegate* unmanaged<void*, nuint>)vt[BlobGetSize])(blob);
        return new ReadOnlySpan<byte>(ptr, checked((int)size));
    }

    private static void Check(int hr, string call)
    {
        if (hr < 0) throw new InvalidOperationException($"{call} failed: 0x{hr:X8}");
    }
}
