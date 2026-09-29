using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Architecture = GcpConfigSim.Core.Models.Architecture;
using GcpConfigSim.Core.Rendering;

namespace GcpConfigSim.App.Forms;

/// <summary>
/// 構成図をクリップボードへ載せる。
///
/// Word / Excel / PowerPoint へ図形として貼れるよう拡張メタファイル (CF_ENHMETAFILE) を、
/// それ以外のアプリ向けにビットマップ (CF_DIB) を、同時に載せる。
/// 貼り付け先は扱える方を選ぶ。
///
/// .NET の Clipboard クラスはメタファイルを正しく扱えないため、Win32 を直接呼んでいる。
/// </summary>
internal static partial class DiagramClipboard
{
    private const uint CfDib = 8;
    private const uint CfEnhMetafile = 14;

    /// <summary>BMP ファイルの先頭にある BITMAPFILEHEADER の大きさ。CF_DIB はこれを除いた部分。</summary>
    private const int BitmapFileHeaderSize = 14;

    /// <summary>構成図をクリップボードへ載せる。</summary>
    public static void Copy(Architecture arch, IIconSource icons, IWin32Window owner)
    {
        using var metafile = DiagramRenderer.CreateMetafile(arch, icons);
        using var bitmap = DiagramRenderer.RenderToBitmap(arch, icons, scale: 2.0);
        bitmap.SetResolution(DiagramRenderer.BaseDpi * 2, DiagramRenderer.BaseDpi * 2);

        // クリップボードへ渡したハンドルは OS の持ち物になるため、こちらでは解放しない。
        // Metafile 側は破棄するので、複製を渡す。
        var hEmf = CopyEnhMetaFile(metafile.GetHenhmetafile(), null);
        if (hEmf == IntPtr.Zero) throw new InvalidOperationException("メタファイルを複製できませんでした。");

        var hDib = CreateDibHandle(bitmap);

        if (!OpenClipboard(owner.Handle))
        {
            DeleteEnhMetaFile(hEmf);
            if (hDib != IntPtr.Zero) GlobalFree(hDib);
            throw new InvalidOperationException("クリップボードを開けませんでした。他のアプリが使用中の可能性があります。");
        }

        try
        {
            EmptyClipboard();

            if (SetClipboardData(CfEnhMetafile, hEmf) == IntPtr.Zero)
            {
                DeleteEnhMetaFile(hEmf);
                throw new InvalidOperationException("メタファイルをクリップボードへ載せられませんでした。");
            }

            if (hDib != IntPtr.Zero && SetClipboardData(CfDib, hDib) == IntPtr.Zero)
                GlobalFree(hDib);
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>ビットマップを CF_DIB 形式のグローバルメモリへ写す。失敗したら IntPtr.Zero。</summary>
    private static IntPtr CreateDibHandle(Bitmap bitmap)
    {
        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Bmp);
            var bytes = stream.ToArray();
            if (bytes.Length <= BitmapFileHeaderSize) return IntPtr.Zero;

            var length = bytes.Length - BitmapFileHeaderSize;
            var handle = GlobalAlloc(GlobalMoveable, (UIntPtr)length);
            if (handle == IntPtr.Zero) return IntPtr.Zero;

            var target = GlobalLock(handle);
            if (target == IntPtr.Zero)
            {
                GlobalFree(handle);
                return IntPtr.Zero;
            }

            try
            {
                Marshal.Copy(bytes, BitmapFileHeaderSize, target, length);
            }
            finally
            {
                GlobalUnlock(handle);
            }
            return handle;
        }
        catch (Exception)
        {
            // ビットマップ側は補助なので、失敗してもメタファイルだけで続ける。
            return IntPtr.Zero;
        }
    }

    private const uint GlobalMoveable = 0x0002;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [LibraryImport("gdi32.dll", EntryPoint = "CopyEnhMetaFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CopyEnhMetaFile(IntPtr hemfSrc, string? lpszFile);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteEnhMetaFile(IntPtr hemf);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalFree(IntPtr hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr hMem);
}
