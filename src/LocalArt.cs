// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
namespace Wop;

// Only known assets from the selected game. No disk cache or fallback art.
static class LocalArt
{
    static readonly Dictionary<string, string> Pins = Parse<Dictionary<string, string>>(Resource("original-art.sha256.json"));
    static readonly Dictionary<string, string> Loose = new()
    {
        ["heli.jpg"] = "data/shop/assets/packs/offline_pack_ah_64d_lightweight_japan.jpg",
        ["tank.jpg"] = "data/shop/assets/packs/offline_pack_germ_leopard_2a4m_can.jpg",
        ["jet.jpg"] = "data/shop/assets/packs/offline_pack_mig_29_9_12_sniper.jpg",
        ["cnflag.svg"] = "data/shop/assets/flag-china.svg",
        ["usflag.png"] = "data/shop/assets/flag-usa.png"
    };
    static readonly Dictionary<string, string> Images = new()
    {
        ["images/profile_headers/profile_header_winterwarrior.avif"] = "sky.avif",
        ["bkg/static_art_uk_destroyer_battle.avif"] = "sea.avif",
        ["bkg/static_art_major_1_81_wide.avif"] = "hero.avif",
        ["images/flags/unit_tooltip/country_usa_modern.avif"] = "uscard.avif",
        ["images/flags/unit_tooltip/country_china.avif"] = "cncard.avif"
    };
    static readonly Dictionary<string, string> Cards = Pins.Keys.Where(n => n.EndsWith(".png") && n.Contains('_')).ToDictionary(n => "ui/images/offline/" + n);
    readonly record struct Slice(int Offset, int Size);
    static int U32(byte[] bytes, int index) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index)));
    static Dictionary<string, Slice> Table(byte[] index, Dictionary<string, string> wanted, long length)
    {
        int names = U32(index, 0), count = U32(index, 4), entries = U32(index, 16);
        Require(names is 32 or 48 && count is > 0 and <= 100000 && count == U32(index, 20) &&
            names + 8 * count <= index.Length && entries <= index.Length - 16 * count, "图片索引无效");
        var found = new Dictionary<string, Slice>();
        for (int i = 0; i < count; i++)
        {
            int pos = U32(index, names + i * 8);
            Require(pos < index.Length, "图片名称越界");
            int end = Array.IndexOf(index, (byte)0, pos, Math.Min(512, index.Length - pos));
            if (end < 0 || !wanted.TryGetValue(Encoding.UTF8.GetString(index, pos, end - pos), out var name)) continue;
            int at = entries + i * 16, off = U32(index, at), size = U32(index, at + 4);
            Require(size is > 0 and <= 2097152 && off <= length - size && found.TryAdd(name, new(off, size)), "图片数据无效");
        }
        return found;
    }
    static FileStream Open(string root, string relative)
    {
        Require(Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(root)!).DriveType != DriveType.Network, "需要本地目录");
        for (DirectoryInfo? d = new(root); d != null; d = d.Parent) Plain(d.FullName);
        return File.Open(Inside(root, relative), FileMode.Open, FileAccess.Read, FileShare.Read);
    }
    static byte[] Bytes(Stream stream, long offset, int count)
    {
        stream.Position = offset;
        var result = new byte[count]; stream.ReadExactly(result); return result;
    }
    static byte[] ReadGui(FileStream stream)
    {
        var header = Bytes(stream, 0, 24);
        Require(header.AsSpan(0, 4).SequenceEqual("VRFx"u8) || header.AsSpan(0, 4).SequenceEqual("VRFs"u8), "GUI 格式异常");
        int start = header[3] == 'x' ? 16 + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(16)) : 16;
        int length = U32(header, 8);
        Require(length is > 0 and <= 67108864, "GUI 过大");
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));
        if ((flags & 0x40000000) == 0) return Bytes(stream, start, length);
        int count = (int)(flags & 0x03ffffff);
        Require(count is >= 32 and <= 33554432 && start <= stream.Length - count, "GUI 长度异常");
        byte[] packed = Bytes(stream, start, count);
        // Standard VRFx packed frame layout used by the game's local wtvromfs reader.
        var prefix = Convert.FromHexString("55aa55aa0ff00ff055aa55aa48124812");
        var suffix = Convert.FromHexString("4812481255aa55aa0ff00ff055aa55aa");
        for (int i = 0; i < 16; i++)
        {
            packed[i] ^= prefix[i];
            packed[(count & ~3) - 16 + i] ^= suffix[i];
        }
        using var decoder = new ZstdSharp.Decompressor();
        byte[] gui = new byte[length];
        Require(decoder.Unwrap(packed.AsSpan(), gui.AsSpan()) == length, "GUI 解压长度异常");
        return gui;
    }
    public sealed record Result(Dictionary<string, string> Images, string[] Missing);
    public static Result Load(string root, bool openWt)
    {
        var result = new Dictionary<string, string>();
        void Accept(string file, byte[] raw)
        {
            if (!Pins.TryGetValue(file, out var hash) || Convert.ToHexStringLower(SHA256.HashData(raw)) != hash) return;
            var mime = Path.GetExtension(file) switch { ".avif" => "avif", ".jpg" => "jpeg", ".png" => "png", ".svg" => "svg+xml", _ => throw new InvalidDataException() };
            result.Add(Path.GetFileNameWithoutExtension(file), "data:image/" + mime + ";base64," + Convert.ToBase64String(raw));
        }
        foreach (var (name, path) in Loose)
        {
            try
            {
                using var file = Open(root, path);
                if (file.Length is > 0 and <= 2097152) Accept(name, Bytes(file, 0, (int)file.Length));
            }
            catch (Exception) {/* Absence reported per slot. */}
        }
        try
        {
            using var file = Open(root, "client/ui/images.vromfs.bin");
            byte[] head = Bytes(file, 0, 16);
            Require(head.AsSpan(0, 4).SequenceEqual("VRFs"u8) && head[15] == 0x80, "图片包版本不匹配");
            int length = U32(head, 8);
            Require(length > 0 && length <= file.Length - 16, "图片包不完整");
            var index = Bytes(file, 16, Math.Min(length, 2000000));
            foreach (var (name, slice) in Table(index, Images, length))
                Accept(name, Bytes(file, 16L + slice.Offset, slice.Size));
        }
        catch (Exception) {/* Preserve independently verified loose files. */}
        if (!openWt)
        {
            try
            {
                using var file = Open(root, "client/gui.vromfs.bin");
                var gui = ReadGui(file);
                foreach (var (name, slice) in Table(gui, Cards, gui.Length))
                    Accept(name, gui.AsSpan(slice.Offset, slice.Size).ToArray());
            }
            catch (Exception) {/* Legacy unit cards are optional. */}
        }
        var missing = Pins.Keys.Where(n => (!openWt || !Cards.ContainsValue(n)) && !result.ContainsKey(Path.GetFileNameWithoutExtension(n))).ToArray();
        return new(result, missing);
    }
}
