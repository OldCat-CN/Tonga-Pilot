using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// 主窗口和 HUD 弹窗使用的启动器图标。可执行文件本身的图标由项目文件中的
/// <c>ApplicationIcon</c> 指定；运行时窗口图标从内嵌的 ICO 资源加载，避免把
/// 外部图标文件复制到发布目录。
/// </summary>
internal static class AppIcon
{
    private const string ResourceName = "TongaPilot.LauncherIcon.ico";

    internal static void Apply(Form form)
    {
        if (TryCreate() is { } icon)
            form.Icon = icon;
    }

    /// <summary>
    /// Loads the embedded launcher icon as a bitmap for custom-drawn HUD
    /// surfaces such as the compact startup loading view.
    /// </summary>
    internal static Bitmap? TryCreateBitmap(int size)
    {
        if (size <= 0)
            return null;

        try
        {
            using var resource = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
            if (resource is null)
                return null;

            using var buffer = new MemoryStream();
            resource.CopyTo(buffer);
            buffer.Position = 0;
            using var icon = new Icon(buffer, size, size);
            return icon.ToBitmap();
        }
        catch
        {
            return null;
        }
    }

    private static Icon? TryCreate()
    {
        try
        {
            using var resource = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
            if (resource is null)
                return null;

            using var buffer = new MemoryStream();
            resource.CopyTo(buffer);
            buffer.Position = 0;
            return new Icon(buffer);
        }
        catch
        {
            // 图标是外观资源，加载失败不应阻止启动器打开。
            return null;
        }
    }
}
