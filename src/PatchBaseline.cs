// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Wop;

internal static class PatchBaseline
{
    // 0.7.2 CLI, trusted.py PIN['before']. This diagnostic never authorizes a patch.
    private readonly record struct Entry(string Name, long Size, string Digest);
    private static readonly Entry[] Required =
    [
        new("manifests/client.json", 8701, "af80e61ede8e38ec7c0e6510ea54cec1ecef590b0fdc573133114ee448b6ce15"),
        new("manifests/published.json", 318227, "8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041"),
        new("backend/maps.py", 28190, "1176253141628b7f21aa502a40cf68ddcb180cf152548827e67afb8a3444a113"),
        new("client/gui.vromfs.bin", 14438090, "166354f8b728f57276c1d8fcaff724dcdf20e7755144bf725b7a389525141522"),
        new("data/mode-worlds/catalog.json", 4874457, "afecba3d35c4483a6a6803cf2ae4dd9d4aa973666b9e9821163036f473a07e31"),
        new("core/reactive_gui.py", 48171, "eba415286deee90f909e4fc78cc4e8d3082ba067edebc94e59aac47797bbaa0c"),
        new("backend/modifications.py", 27719, "7fbcf145a484b5d4533b0aa36bd077bdd6f84e9745044bc65f8c40fc6e74fc87"),
        new("backend/service.py", 313738, "f173895dafe1d520da4d8bea7b6a6717a8fbec97fe5034032baa63717ec5078a"),
        new("data/modification-catalog.json", 12866485, "3c3a4ca6924fc4190f8c9c2affe95e4ce76b9be9dfa3847c5de74adcba70a0b9"),
        new("client/win64/aces.exe", 138374656, "b4513f5e0ccebe85b9c6cf61211f1f56edd79f99fe92eadc775a7a63a8c6b40a")
    ];

    private enum Result { Match, Missing, Denied, Busy, Different, Unsafe, Unknown }
    private static readonly (string Message, bool Retryable) None = ("", false);

    // Called after failed status/prelaunch only. Retryable requests a new CLI verdict.
    internal static (string Message, bool Retryable) Inspect(string root, string code)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(root) || string.IsNullOrEmpty(code)) return None;
            bool manifests = code == "wrong_build";
            bool generic = code is "unsafe_path" or "PermissionError" or "FileNotFoundError"
                or "NotADirectoryError" or "IsADirectoryError";
            Entry? single = null;
            if (!manifests && !generic)
            {
                foreach (var item in Required)
                    if (code == "baseline:" + item.Name) { single = item; break; }
                if (single is null) return None;
            }

            var path = root.Replace('/', '\\').TrimEnd('\\');
            if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
                || path.AsSpan(2).Contains(':') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                || Path.GetFullPath(path) != path
                || new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable)) return None;
            foreach (var part in path[3..].Split('\\'))
                if (part.Length == 0 || part.EndsWith(' ') || part.EndsWith('.') || part.Contains('*') || part.Contains('?')) return None;

            if (single is Entry file)
                return Describe(file.Name, Probe(path, file, true));

            // Without an exact failed path the caller may have a valid installed
            // patch. Do not compare any mutable target to its stock bytes.
            (string Message, bool Retryable) busy = None;
            bool unknown = false;
            for (int i = 0; i < (manifests ? 2 : Required.Length); i++)
            {
                var item = Required[i];
                var result = Probe(path, item, manifests);
                if (result == Result.Unknown) { unknown = true; continue; }
                if (result == Result.Match) continue;
                if (result == Result.Busy) { if (!busy.Retryable) busy = Describe(item.Name, result); continue; }
                return Describe(item.Name, result);
            }
            if (unknown) return None;
            if (busy.Retryable) return busy;
            if (manifests)
                return ("本次读取 manifests/client.json 和 manifests/published.json 均与原版一致。请刷新本地状态重试。", true);
        }
        catch (Exception) { /* Keep the original refusal. No absolute paths or OS messages. */ }
        return None;
    }

    private static (string, bool) Describe(string name, Result result) => result switch
    {
        Result.Busy => ($"{name} 正被占用。请等待占用结束后刷新本地状态。", true),
        Result.Missing => ($"缺少文件 {name}。请确认游戏目录。" + ReferenceHint(name), false),
        Result.Denied => ($"没有读取 {name} 的权限。请检查当前账户对文件及所在目录的读取权限。", false),
        Result.Different => ($"{name} 的文件内容与 OpenWT 1.0.2 原版不一致。" + ReferenceHint(name), false),
        Result.Unsafe => ($"{name} 路径异常。请确认使用本机原始目录，检查链接或同名目录。", false),
        Result.Match => ($"本次读取 {name} 与原版一致。请刷新本地状态重试。", true),
        _ => None
    };

    private static string ReferenceHint(string name) => name is
        "backend/modifications.py" or "data/modification-catalog.json" or "data/mode-worlds/catalog.json"
        ? "差分 ZIP 不包含此文件，请与 OpenWT 1.0.2 完整包原件核对。"
        : "请与 OpenWT 1.0.2 完整包原件核对，使用差分 ZIP 时可查看更新预览。";

    private static Result WinError(int error) => error switch
    {
        2 or 3 => Result.Missing,
        5 => Result.Denied,
        32 or 33 => Result.Busy,
        _ => Result.Unknown
    };

    // Keep ancestor handles open without delete sharing while opening the leaf.
    // OPEN_REPARSE_POINT prevents a final-component link from being followed.
    private static Result Probe(string root, Entry file, bool hash)
    {
        var parts = (root[3..] + "\\" + file.Name.Replace('/', '\\')).Split('\\');
        int rootParts = root[3..].Split('\\').Length;
        var guards = new SafeFileHandle[parts.Length - 1];
        try
        {
            string path = @"\\?\" + root[..2];
            for (int i = 0; i < guards.Length; i++)
            {
                path += "\\" + parts[i];
                var handle = CreateFileW(path, 0, FileShare.ReadWrite, IntPtr.Zero, OpenExisting,
                    OpenReparsePoint | BackupSemantics, IntPtr.Zero);
                guards[i] = handle;
                if (handle.IsInvalid)
                {
                    var error = WinError(Marshal.GetLastWin32Error());
                    if (i < rootParts && error == Result.Missing) return Result.Unknown;
                    return error;
                }
                if (!GetFileInformationByHandle(handle, out var dir)) return Result.Unknown;
                if ((dir.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    return Result.Unsafe;
            }
            path += "\\" + parts[^1];
            using var metadata = CreateFileW(path, 0, FileShare.ReadWrite, IntPtr.Zero, OpenExisting,
                OpenReparsePoint | BackupSemantics, IntPtr.Zero);
            if (metadata.IsInvalid) return WinError(Marshal.GetLastWin32Error());
            if (!GetFileInformationByHandle(metadata, out var info)) return Result.Unknown;
            if (!Plain(info)) return Result.Unsafe;
            using var input = CreateFileW(path, GenericRead, FileShare.Read, IntPtr.Zero, OpenExisting,
                OpenReparsePoint, IntPtr.Zero);
            if (input.IsInvalid) return WinError(Marshal.GetLastWin32Error());
            if (!GetFileInformationByHandle(input, out var opened)) return Result.Unknown;
            if (!Plain(opened) || info.Volume != opened.Volume || info.IndexHi != opened.IndexHi
                || info.IndexLo != opened.IndexLo) return Result.Unsafe;
            using var stream = new FileStream(input, FileAccess.Read);
            if (!hash)
            {
                _ = stream.ReadByte();
                return Result.Match;
            }
            if (stream.Length != file.Size) return Result.Different;
            return Convert.ToHexStringLower(SHA256.HashData(stream)) == file.Digest ? Result.Match : Result.Different;
        }
        catch (UnauthorizedAccessException) { return Result.Denied; }
        catch (IOException ex) when ((ex.HResult & 0xffff0000) == 0x80070000)
        {
            return WinError(ex.HResult & 0xffff);
        }
        finally
        {
            foreach (var guard in guards) guard?.Dispose();
        }
    }

    private static bool Plain(FileInfoNative data) => data.Links == 1 &&
        (data.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) == 0;

    private const uint OpenExisting = 3, GenericRead = 0x80000000,
        BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
        internal uint Volume, SizeHi, SizeLo, Links, IndexHi, IndexLo;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);
}
