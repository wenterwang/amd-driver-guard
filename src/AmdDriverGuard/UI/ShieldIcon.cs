using System.Drawing;
using System.Drawing.Drawing2D;

namespace AmdDriverGuard.UI;

/// <summary>
/// 动态绘制托盘图标（字母 A = AMD，绿/黄/红三色），无需外部 ico 资源文件。
/// 颜色编码状态：绿=正常、黄=关注、红=异常/TDR。
/// </summary>
public static class ShieldIcon
{
    public enum Tone { Normal, Attention, Abnormal }

    public static Icon Create(Tone tone)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        var (fill, edge) = tone switch
        {
            Tone.Normal => (Color.FromArgb(46, 160, 67), Color.FromArgb(28, 102, 43)),     // 绿
            Tone.Attention => (Color.FromArgb(240, 173, 32), Color.FromArgb(156, 108, 12)), // 黄
            _ => (Color.FromArgb(207, 34, 46), Color.FromArgb(140, 20, 28))                // 红
        };

        // 盾牌轮廓 + 字母 A（AMD 标识）
        using var brush = new LinearGradientBrush(new Rectangle(1, 1, 30, 30), fill, edge, LinearGradientMode.Vertical);
        Point[] shield =
        {
            new(16, 1),   // 顶部中点
            new(29, 5),   // 右肩
            new(29, 15),  // 右侧
            new(26, 22),  // 右下收腰
            new(16, 30),  // 底部尖角
            new(6, 22),   // 左下收腰
            new(3, 15),   // 左侧
            new(3, 5)     // 左肩
        };
        g.FillPolygon(brush, shield);
        using var pen = new Pen(edge, 1.5f);
        g.DrawPolygon(pen, shield);

        using var font = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("A", font, Brushes.White, new RectangleF(0, -1, size, size - 1), sf);

        // FromHandle 返回的 Icon 依赖 bitmap 的 HICON 句柄，Clone 会复制数据，
        // 使图标在 bmp 释放后仍有效（否则句柄悬空，NotifyIcon 赋值时崩溃）
        using var temp = Icon.FromHandle(bmp.GetHicon());
        return (Icon)temp.Clone();
    }
}
