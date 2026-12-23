// The built-in Bluebell's animated WebP, decoded by Google's own libwebp 1.6.0 (linked at build time from its official static
// libraries into deepfall_webp.dll beside Deepfall.exe, which needs only KERNEL32: no VC++ runtime to install). Every
// frame, premultiplied BGRA as WPF's Pbgra32 wants it, is copied into one six-column grid and frozen, so nothing but
// those pixels leaves the worker thread. Imported skins stay PNG.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Deepfall
{
    static class WebP
    {
        const string Dll = "deepfall_webp.dll";
        const int Abi = 0x0107, BgrA = 8;   // WEBP_DEMUX_ABI_VERSION and MODE_bgrA in libwebp 1.6.0's demux.h and decode.h
        [StructLayout(LayoutKind.Sequential)] struct Options { public int Mode, Threads, P0, P1, P2, P3, P4, P5, P6; }
        [StructLayout(LayoutKind.Sequential)] struct Info { public uint Width, Height, Loop, Background, Frames, P0, P1, P2, P3; }
        [StructLayout(LayoutKind.Sequential)] struct Data { public IntPtr Bytes; public UIntPtr Size; }
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int WebPAnimDecoderOptionsInitInternal(ref Options o, int abi);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr WebPAnimDecoderNewInternal(ref Data d, ref Options o, int abi);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int WebPAnimDecoderGetInfo(IntPtr dec, out Info info);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int WebPAnimDecoderGetNext(IntPtr dec, out IntPtr buf, out int timestamp);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void WebPAnimDecoderDelete(IntPtr dec);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
        // From the app's own folder (a test host's process may live elsewhere); later calls find it loaded.
        static WebP() => LoadLibrary(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Dll));

        public static BitmapSource Grid(Clip c, Func<bool>? stale)
        {
            var bytes = File.ReadAllBytes(c.File);
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            var dec = IntPtr.Zero;
            try
            {
                var o = new Options();
                if (WebPAnimDecoderOptionsInitInternal(ref o, Abi) == 0) throw new Refusal("The WebP decoder library version is incompatible.");
                o.Mode = BgrA;
                var d = new Data { Bytes = pin.AddrOfPinnedObject(), Size = (UIntPtr)bytes.Length };
                dec = WebPAnimDecoderNewInternal(ref d, ref o, Abi);
                if (dec == IntPtr.Zero || WebPAnimDecoderGetInfo(dec, out var info) == 0 || info.Width != c.Width || info.Height != c.Height || info.Frames != c.Count)
                    throw new Refusal("The animated image does not match the manifest.");
                int w = c.Width, h = c.Height, stride = c.Columns * w * 4, rows = (c.Count + c.Columns - 1) / c.Columns;
                var pixels = new byte[stride * rows * h];
                for (var i = 0; i < c.Count; i++)
                {
                    if (stale?.Invoke() == true) throw new OperationCanceledException();
                    // The frame belongs to the decoder and is only good until the next call: copied row by row at once.
                    if (WebPAnimDecoderGetNext(dec, out var frame, out _) == 0) throw new Refusal("The animated image could not be read in full.");
                    var (x, y, _, _) = c.Cell(i);
                    for (var r = 0; r < h; r++) Marshal.Copy(frame + r * w * 4, pixels, (y + r) * stride + x * 4, w * 4);
                }
                var grid = BitmapSource.Create(c.Columns * w, rows * h, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                grid.Freeze();
                return grid;
            }
            finally
            {
                if (dec != IntPtr.Zero) WebPAnimDecoderDelete(dec);
                pin.Free();
            }
        }
    }
}
