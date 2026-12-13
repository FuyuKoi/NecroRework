using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;

namespace NecroRework;

/// <summary>
/// 贴图读取：优先从程序集内嵌资源里拿，拿不到再退回 mod 目录下的同名文件。
/// 这样把 png 内嵌进 dll 之后，发布只需要 dll + json 两个文件，
/// 但玩家如果手里还有散装 png（旧包/自己替换），旧路径依旧能用。
/// </summary>
internal static class EmbeddedAssets
{
    private static Assembly? _assembly;

    private static Assembly Assembly => _assembly ??= typeof(EmbeddedAssets).Assembly;

    /// <summary>按文件名（如 drag.png）取内嵌资源，没有就返回 null。</summary>
    internal static Texture2D? TryLoad(string fileName)
    {
        Image? image = TryLoadImage(fileName);
        return image == null ? null : ImageTexture.CreateFromImage(image);
    }

    /// <summary>同上，但返回原始 Image（有的地方要拿 Image 自己算 UV/尺寸）。</summary>
    internal static Image? TryLoadImage(string fileName)
    {
        try
        {
            if (string.IsNullOrEmpty(fileName)) return null;

            string[] names = Assembly.GetManifestResourceNames();
            if (names.Length == 0) return null;

            string? match = names.FirstOrDefault(n =>
                n.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));

            if (match == null) return null;

            using Stream? stream = Assembly.GetManifestResourceStream(match);
            if (stream == null) return null;

            using var memory = new MemoryStream();
            stream.CopyTo(memory);

            var image = new Image();
            Error error = image.LoadPngFromBuffer(memory.ToArray());
            if (error != Error.Ok || image.IsEmpty()) return null;

            return image;
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 内嵌贴图 {fileName} 读取失败，改走文件路径：{e.Message}");
            return null;
        }
    }
}
