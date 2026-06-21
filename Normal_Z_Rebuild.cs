using PaintDotNet;
using PaintDotNet.Effects;
using PaintDotNet.Imaging;
using PaintDotNet.PropertySystem;
using PaintDotNet.Rendering;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NormalZRebuildPlugin;

[PaintDotNet.PluginSupportInfo<NormalZRebuildPluginSupportInfo>]
public sealed class NormalZRebuildEffect
    : BitmapEffect<PropertyBasedEffectConfigToken>
{
    private enum PropertyNames
    {
        UseNormalRebuild,
        NormalXChannel,
        NormalYChannel,
        NormalZOutputChannel,
        InspectFilePath,
    }

    private enum ChannelComponent
    {
        R = 0,
        G = 1,
        B = 2,
        A = 3,
    }

    private IEffectInputBitmap<ColorBgra32>? sourceBitmap;
    private bool useNormalRebuild = true;
    private ChannelComponent normalXChannel = ChannelComponent.R;
    private ChannelComponent normalYChannel = ChannelComponent.G;
    private ChannelComponent normalZOutputChannel = ChannelComponent.B;
    private string inspectFilePath = string.Empty;
    private string? lastInspectPath;
    private int[]? cachedOverlayBuffer;
    private int cachedOverlayWidth;
    private int cachedOverlayHeight;
    private readonly object overlayLock = new object();

    public NormalZRebuildEffect()
        : base(
            "法线 Z 重建",
            null,
            BitmapEffectOptions.Create() with
            {
                IsConfigurable = true
            })
    {
    }

    private static PropertyCollection CreatePropertyCollection()
    {
        List<Property> properties = new List<Property>
        {
            new BooleanProperty(PropertyNames.UseNormalRebuild, true),
            StaticListChoiceProperty.CreateForEnum<ChannelComponent>(PropertyNames.NormalXChannel, ChannelComponent.R, false),
            StaticListChoiceProperty.CreateForEnum<ChannelComponent>(PropertyNames.NormalYChannel, ChannelComponent.G, false),
            StaticListChoiceProperty.CreateForEnum<ChannelComponent>(PropertyNames.NormalZOutputChannel, ChannelComponent.B, false),
            new StringProperty(PropertyNames.InspectFilePath, string.Empty),
        };

        return new PropertyCollection(properties);
    }

    private static PropertyBasedEffectConfigToken CreateDefaultToken()
    {
        return new PropertyBasedEffectConfigToken(CreatePropertyCollection());
    }

    protected override IEffectConfigForm OnCreateConfigForm()
    {
        return new NormalZRebuildConfigForm();
    }

    protected override void OnInitializeRenderInfo(IBitmapEffectRenderInfo renderInfo)
    {
        this.sourceBitmap = this.Environment.GetSourceBitmapBgra32();
        renderInfo.Schedule = BitmapEffectRenderingSchedule.None;
        base.OnInitializeRenderInfo(renderInfo);
    }

    protected override void OnSetToken(PropertyBasedEffectConfigToken? newToken)
    {
        newToken ??= CreateDefaultToken();

        this.useNormalRebuild = newToken.GetProperty<BooleanProperty>(PropertyNames.UseNormalRebuild)!.Value;
        this.normalXChannel = (ChannelComponent)newToken.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalXChannel)!.Value;
        this.normalYChannel = (ChannelComponent)newToken.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalYChannel)!.Value;
        this.normalZOutputChannel = (ChannelComponent)newToken.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalZOutputChannel)!.Value;
        this.inspectFilePath = newToken.GetProperty<StringProperty>(PropertyNames.InspectFilePath)!.Value.Trim();

        base.OnSetToken(newToken);
    }

    protected override void OnRender(IBitmapEffectOutput output)
    {
        IEffectInputBitmap<ColorBgra32> sourceBitmap = this.sourceBitmap ?? this.Environment.GetSourceBitmapBgra32();
        int canvasWidth = sourceBitmap.Size.Width;
        int canvasHeight = sourceBitmap.Size.Height;

        using IBitmapLock<ColorBgra32> sourceLock = sourceBitmap.Lock(new RectInt32(0, 0, canvasWidth, canvasHeight));
        using IBitmapLock<ColorBgra32> outputLock = output.LockBgra32();

        RegionPtr<ColorBgra32> sourceRegion = sourceLock.AsRegionPtr();
        RegionPtr<ColorBgra32> outputRegion = outputLock.AsRegionPtr();

        for (int y = 0; y < output.Bounds.Height; y++)
        {
            if (this.IsCancelRequested)
            {
                return;
            }

            int absoluteY = output.Bounds.Y + y;
            for (int x = 0; x < output.Bounds.Width; x++)
            {
                int absoluteX = output.Bounds.X + x;
                ColorBgra32 srcPixel = sourceRegion[absoluteX, absoluteY];
                ColorBgra32 dstPixel = srcPixel;

                if (this.useNormalRebuild)
                {
                    float xValue = GetChannel(srcPixel, this.normalXChannel) / 127.5f - 1f;
                    float yValue = GetChannel(srcPixel, this.normalYChannel) / 127.5f - 1f;
                    float zSquared = 1f - (xValue * xValue) - (yValue * yValue);
                    float zValue = zSquared > 0f ? MathF.Sqrt(zSquared) : 0f;
                    byte zByte = (byte)Math.Clamp((zValue * 255f) + 0.5f, 0f, 255f);
                    SetChannel(ref dstPixel, this.normalZOutputChannel, zByte);
                }

                outputRegion[x, y] = dstPixel;
            }
        }

        string cleanInspectPath = this.inspectFilePath.Trim('"').Trim();
        if (cleanInspectPath.Length > 0)
        {
            OverlayInfoText(output, outputRegion, cleanInspectPath, canvasWidth, canvasHeight);
        }
    }

    private void OverlayInfoText(
        IBitmapEffectOutput output,
        RegionPtr<ColorBgra32> outputRegion,
        string cleanInspectPath,
        int canvasWidth,
        int canvasHeight)
    {
        int[]? bufferToUse;
        int overlayWidth;
        int overlayHeight;

        lock (this.overlayLock)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(cleanInspectPath, this.lastInspectPath)
                || this.cachedOverlayBuffer == null
                || this.cachedOverlayWidth != canvasWidth
                || this.cachedOverlayHeight != canvasHeight)
            {
                this.lastInspectPath = cleanInspectPath;
                this.cachedOverlayBuffer = null;

                try
                {
                    string info = GetFileInfo(cleanInspectPath);
                    CreateOverlayBuffer(info, canvasWidth, canvasHeight, out this.cachedOverlayBuffer, out this.cachedOverlayWidth, out this.cachedOverlayHeight);
                }
                catch (Exception ex)
                {
                    CreateOverlayBuffer("无法读取文件：\n" + ex.Message, canvasWidth, canvasHeight, out this.cachedOverlayBuffer, out this.cachedOverlayWidth, out this.cachedOverlayHeight);
                }
            }

            bufferToUse = this.cachedOverlayBuffer;
            overlayWidth = this.cachedOverlayWidth;
            overlayHeight = this.cachedOverlayHeight;
        }

        if (bufferToUse == null || overlayWidth <= 0 || overlayHeight <= 0)
        {
            return;
        }

        for (int y = 0; y < output.Bounds.Height; y++)
        {
            int absoluteY = output.Bounds.Y + y;
            if (absoluteY >= overlayHeight)
            {
                break;
            }

            int rowOffset = absoluteY * overlayWidth;
            for (int x = 0; x < output.Bounds.Width; x++)
            {
                int absoluteX = output.Bounds.X + x;
                if (absoluteX >= overlayWidth)
                {
                    break;
                }

                int colorValue = bufferToUse[rowOffset + absoluteX];
                byte alpha = (byte)((colorValue >> 24) & 0xff);
                if (alpha == 0)
                {
                    continue;
                }

                byte blue = (byte)(colorValue & 0xff);
                byte green = (byte)((colorValue >> 8) & 0xff);
                byte red = (byte)((colorValue >> 16) & 0xff);
                outputRegion[x, y] = ColorBgra32.FromBgra(blue, green, red, 255);
            }
        }
    }

    private static byte GetChannel(ColorBgra32 pixel, ChannelComponent channel)
    {
        return channel switch
        {
            ChannelComponent.R => pixel.R,
            ChannelComponent.G => pixel.G,
            ChannelComponent.B => pixel.B,
            ChannelComponent.A => pixel.A,
            _ => pixel.A,
        };
    }

    private static void SetChannel(ref ColorBgra32 pixel, ChannelComponent channel, byte value)
    {
        switch (channel)
        {
            case ChannelComponent.R:
                pixel.R = value;
                break;
            case ChannelComponent.G:
                pixel.G = value;
                break;
            case ChannelComponent.B:
                pixel.B = value;
                break;
            default:
                pixel.A = value;
                break;
        }
    }

    private static void CreateOverlayBuffer(string text, int width, int height, out int[] buffer, out int outWidth, out int outHeight)
    {
        width = Math.Clamp(width, 100, 4096);
        height = Math.Clamp(height, 100, 4096);

        float fontSize = Math.Max(14f, width / 40f);

        using Bitmap bitmap = new Bitmap(width, height);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            using Font font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            SizeF textSize = graphics.MeasureString(text, font, width - 20);
            int backgroundHeight = Math.Min(height, (int)Math.Ceiling(textSize.Height + fontSize));

            using SolidBrush backgroundBrush = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
            graphics.FillRectangle(backgroundBrush, 0, 0, width, backgroundHeight);

            float margin = fontSize / 2f;
            graphics.DrawString(text, font, Brushes.Yellow, margin, margin);
        }

        outWidth = width;
        outHeight = height;
        buffer = new int[width * height];

        BitmapData bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        try
        {
            Marshal.Copy(bitmapData.Scan0, buffer, 0, buffer.Length);
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }
    }

    private static string GetFileInfo(string path)
    {
        if (!File.Exists(path))
        {
            return "未找到文件：\n" + path;
        }

        try
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".dds")
            {
                return ParseDds(path);
            }

            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using Bitmap bitmap = new Bitmap(stream);

            return $"文件：{Path.GetFileName(path)}\n格式：{bitmap.PixelFormat}\n尺寸：{bitmap.Width} x {bitmap.Height}";
        }
        catch (Exception ex)
        {
            return "错误：" + ex.Message;
        }
    }

    private static string ParseDds(string path)
    {
        byte[] header = new byte[148];
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            int bytesRead = stream.Read(header, 0, header.Length);
            if (bytesRead < 128)
            {
                return "文件：" + Path.GetFileName(path) + "\n错误：DDS 文件头过小。";
            }
        }

        if (header[0] != 'D' || header[1] != 'D' || header[2] != 'S' || header[3] != ' ')
        {
            return "文件：" + Path.GetFileName(path) + "\n错误：无效的 DDS 文件标识。";
        }

        int height = BitConverter.ToInt32(header, 12);
        int width = BitConverter.ToInt32(header, 16);
        int mipCount = Math.Max(1, BitConverter.ToInt32(header, 28));
        uint fourCc = BitConverter.ToUInt32(header, 84);
        string format = fourCc == 0x30315844
            ? GetDxgiFormatString(BitConverter.ToUInt32(header, 128))
            : "旧版格式：" + GetFourCcString(fourCc);

        return $"文件：{Path.GetFileName(path)}\n格式：{format}\n尺寸：{width} x {height}\nMip 层级：{mipCount}";
    }

    private static string GetFourCcString(uint fourCc)
    {
        if (fourCc < 256)
        {
            return fourCc switch
            {
                36 => "D3DFMT_A16B16G16R16 / RGBA 64 位整数",
                110 => "D3DFMT_Q16W16V16U16 / UVWQ 有符号 16 位",
                111 => "D3DFMT_R16F / R 16 位浮点",
                112 => "D3DFMT_G16R16F / RG 32 位浮点",
                113 => "D3DFMT_A16B16G16R16F / RGBA 64 位浮点",
                114 => "D3DFMT_R32F / R 32 位浮点",
                115 => "D3DFMT_G32R32F / RG 64 位浮点",
                116 => "D3DFMT_A32B32G32R32F / RGBA 128 位浮点",
                117 => "D3DFMT_CxV8U8 / 压缩法线贴图",
                _ => $"D3DFMT 枚举值 {fourCc}",
            };
        }

        char[] chars =
        {
            (char)(fourCc & 0xff),
            (char)((fourCc >> 8) & 0xff),
            (char)((fourCc >> 16) & 0xff),
            (char)((fourCc >> 24) & 0xff),
        };

        string code = new string(chars);
        return code switch
        {
            "DXT1" => "DXT1 / BC1",
            "DXT2" => "DXT2 / BC2 预乘 Alpha",
            "DXT3" => "DXT3 / BC2 显式 Alpha",
            "DXT4" => "DXT4 / BC3 预乘 Alpha",
            "DXT5" => "DXT5 / BC3 插值 Alpha",
            "ATI1" or "BC4U" => "ATI1/BC4U / BC4 无符号",
            "BC4S" => "BC4S / BC4 有符号",
            "ATI2" or "BC5U" => "ATI2/BC5U / BC5 无符号 XY 法线",
            "BC5S" => "BC5S / BC5 有符号 XY 法线",
            "BC6H" => "BC6H / HDR RGB",
            "BC7L" => "BC7L / BC7 RGBA",
            "RGBG" => "RGBG / R8G8_B8G8",
            "GRGB" => "GRGB / G8R8_G8B8",
            "UYVY" => "UYVY / YUV 4:2:2",
            "YUY2" => "YUY2 / YUV 4:2:2",
            "RXGB" => "RXGB / 法线贴图变体",
            "xGBR" => "xGBR / 法线贴图变体",
            "RBGX" => "RBGX / 旧版格式",
            _ => IsPrintableFourCc(code)
                ? $"\"{code}\" (FourCC 0x{fourCc:X8})"
                : $"非文本 FourCC 0x{fourCc:X8}",
        };
    }

    private static string GetDxgiFormatString(uint format)
    {
        return format switch
        {
            70 => "BC1_TYPELESS",
            71 => "BC1_UNORM",
            72 => "BC1_UNORM_SRGB",
            73 => "BC2_TYPELESS",
            74 => "BC2_UNORM",
            75 => "BC2_UNORM_SRGB",
            76 => "BC3_TYPELESS",
            77 => "BC3_UNORM",
            78 => "BC3_UNORM_SRGB",
            79 => "BC4_TYPELESS",
            80 => "BC4_UNORM",
            81 => "BC4_SNORM",
            82 => "BC5_TYPELESS",
            83 => "BC5_UNORM",
            84 => "BC5_SNORM",
            87 => "B8G8R8A8_UNORM",
            88 => "B8G8R8X8_UNORM",
            90 => "B8G8R8A8_TYPELESS",
            91 => "B8G8R8A8_UNORM_SRGB",
            95 => "BC6H_SF16",
            96 => "BC6H_UF16",
            98 => "BC7_UNORM",
            99 => "BC7_UNORM_SRGB",
            _ => "DXGI_" + format,
        };
    }

    private static bool IsPrintableFourCc(string value)
    {
        foreach (char ch in value)
        {
            if (ch < 32 || ch > 126)
            {
                return false;
            }
        }

        return true;
    }

    private sealed class NormalZRebuildConfigForm
        : EffectConfigForm<NormalZRebuildEffect, PropertyBasedEffectConfigToken>
    {
        private const int DialogMinimumWidth = 440;

        private readonly TableLayoutPanel rootPanel;
        private readonly CheckBox useNormalRebuildCheckBox;
        private readonly ComboBox normalXChannelComboBox;
        private readonly ComboBox normalYChannelComboBox;
        private readonly ComboBox normalZOutputChannelComboBox;
        private readonly TextBox inspectFilePathTextBox;
        private readonly Button browseButton;
        private readonly Button clearFileButton;
        private readonly Button okButton;
        private readonly Button cancelButton;
        private bool suppressTokenUpdates;

        public NormalZRebuildConfigForm()
        {
            this.Text = "法线 Z 重建";
            this.Padding = new Padding(12);
            this.AutoSize = true;
            this.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            this.rootPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
            };
            this.rootPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            Controls.Add(this.rootPanel);

            this.useNormalRebuildCheckBox = new CheckBox
            {
                AutoSize = true,
                Text = "启用法线 Z 重建",
                Margin = new Padding(0, 0, 0, 8),
            };
            this.rootPanel.Controls.Add(this.useNormalRebuildCheckBox, 0, 0);

            GroupBox channelGroupBox = CreateGroupBox("通道设置");
            TableLayoutPanel channelPanel = CreateTwoColumnPanel();
            channelGroupBox.Controls.Add(channelPanel);
            this.rootPanel.Controls.Add(channelGroupBox, 0, 1);

            this.normalXChannelComboBox = CreateChannelComboBox();
            this.normalYChannelComboBox = CreateChannelComboBox();
            this.normalZOutputChannelComboBox = CreateChannelComboBox();

            AddLabeledControl(channelPanel, 0, "X 输入", this.normalXChannelComboBox);
            AddLabeledControl(channelPanel, 1, "Y 输入", this.normalYChannelComboBox);
            AddLabeledControl(channelPanel, 2, "Z 输出", this.normalZOutputChannelComboBox);

            GroupBox inspectGroupBox = CreateGroupBox("文件头信息覆盖");
            TableLayoutPanel inspectPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                Dock = DockStyle.Top,
                Margin = Padding.Empty,
            };
            inspectPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            inspectPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            inspectPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            inspectGroupBox.Controls.Add(inspectPanel);

            this.inspectFilePathTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0, 0, 8, 0),
            };
            this.browseButton = CreateActionButton("浏览");
            this.clearFileButton = CreateActionButton("清空");
            inspectPanel.Controls.Add(this.inspectFilePathTextBox, 0, 0);
            inspectPanel.Controls.Add(this.browseButton, 1, 0);
            inspectPanel.Controls.Add(this.clearFileButton, 2, 0);

            Label inspectHintLabel = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 0),
                Text = "可选。将 DDS 或常见图片文件头信息覆盖显示在预览上。",
            };
            inspectPanel.Controls.Add(inspectHintLabel, 0, 1);
            inspectPanel.SetColumnSpan(inspectHintLabel, 3);
            this.rootPanel.Controls.Add(inspectGroupBox, 0, 2);

            FlowLayoutPanel buttonPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 12, 0, 0),
                WrapContents = false,
            };
            this.okButton = CreateActionButton("确定");
            this.cancelButton = CreateActionButton("取消");
            buttonPanel.Controls.Add(this.okButton);
            buttonPanel.Controls.Add(this.cancelButton);
            this.rootPanel.Controls.Add(buttonPanel, 0, 3);

            this.useNormalRebuildCheckBox.CheckedChanged += ControlValueChanged;
            this.normalXChannelComboBox.SelectedIndexChanged += ControlValueChanged;
            this.normalYChannelComboBox.SelectedIndexChanged += ControlValueChanged;
            this.normalZOutputChannelComboBox.SelectedIndexChanged += ControlValueChanged;
            this.inspectFilePathTextBox.TextChanged += ControlValueChanged;
            this.browseButton.Click += BrowseButtonClicked;
            this.clearFileButton.Click += ClearFileButtonClicked;
            this.okButton.Click += OkButtonClicked;
            this.cancelButton.Click += CancelButtonClicked;
        }

        protected override EffectConfigToken OnCreateInitialToken()
        {
            return CreateDefaultToken();
        }

        protected override void OnUpdateDialogFromToken(PropertyBasedEffectConfigToken token)
        {
            this.suppressTokenUpdates = true;

            try
            {
                this.useNormalRebuildCheckBox.Checked = token.GetProperty<BooleanProperty>(PropertyNames.UseNormalRebuild)!.Value;
                SelectChannel(this.normalXChannelComboBox, (ChannelComponent)token.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalXChannel)!.Value);
                SelectChannel(this.normalYChannelComboBox, (ChannelComponent)token.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalYChannel)!.Value);
                SelectChannel(this.normalZOutputChannelComboBox, (ChannelComponent)token.GetProperty<StaticListChoiceProperty>(PropertyNames.NormalZOutputChannel)!.Value);
                this.inspectFilePathTextBox.Text = token.GetProperty<StringProperty>(PropertyNames.InspectFilePath)!.Value;
                ConfigureHostForm();
            }
            finally
            {
                this.suppressTokenUpdates = false;
            }
        }

        protected override void OnUpdateTokenFromDialog(PropertyBasedEffectConfigToken dstToken)
        {
            dstToken.SetPropertyValue(PropertyNames.UseNormalRebuild, this.useNormalRebuildCheckBox.Checked);
            dstToken.SetPropertyValue(PropertyNames.NormalXChannel, GetSelectedChannel(this.normalXChannelComboBox, ChannelComponent.R));
            dstToken.SetPropertyValue(PropertyNames.NormalYChannel, GetSelectedChannel(this.normalYChannelComboBox, ChannelComponent.G));
            dstToken.SetPropertyValue(PropertyNames.NormalZOutputChannel, GetSelectedChannel(this.normalZOutputChannelComboBox, ChannelComponent.B));
            dstToken.SetPropertyValue(PropertyNames.InspectFilePath, this.inspectFilePathTextBox.Text.Trim());
        }

        private static GroupBox CreateGroupBox(string text)
        {
            return new GroupBox
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(10, 8, 10, 10),
                Text = text,
            };
        }

        private static TableLayoutPanel CreateTwoColumnPanel()
        {
            TableLayoutPanel panel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Dock = DockStyle.Top,
                Margin = Padding.Empty,
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            return panel;
        }

        private static void AddLabeledControl(TableLayoutPanel panel, int row, string labelText, Control control)
        {
            Label label = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 6, 12, 0),
                Text = labelText,
            };
            control.Anchor = AnchorStyles.Left;
            control.Margin = new Padding(0, 2, 0, 2);

            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(label, 0, row);
            panel.Controls.Add(control, 1, row);
        }

        private static ComboBox CreateChannelComboBox()
        {
            ComboBox comboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 120,
            };

            comboBox.Items.Add(new ChannelChoice("R", ChannelComponent.R));
            comboBox.Items.Add(new ChannelChoice("G", ChannelComponent.G));
            comboBox.Items.Add(new ChannelChoice("B", ChannelComponent.B));
            comboBox.Items.Add(new ChannelChoice("A", ChannelComponent.A));
            return comboBox;
        }

        private static Button CreateActionButton(string text)
        {
            return new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(4, 0, 0, 0),
                MinimumSize = new Size(76, 28),
                Text = text,
                UseVisualStyleBackColor = true,
            };
        }

        private void ControlValueChanged(object? sender, EventArgs e)
        {
            if (this.suppressTokenUpdates)
            {
                return;
            }

            UpdateTokenFromDialog();
        }

        private void BrowseButtonClicked(object? sender, EventArgs e)
        {
            using OpenFileDialog dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = "支持的文件|*.dds;*.png;*.jpg;*.jpeg;*.tga;*.bmp|DDS 文件|*.dds|图片文件|*.png;*.jpg;*.jpeg;*.tga;*.bmp|所有文件|*.*",
                Title = "选择要查看文件头的文件",
            };

            if (!string.IsNullOrWhiteSpace(this.inspectFilePathTextBox.Text))
            {
                dialog.FileName = this.inspectFilePathTextBox.Text.Trim('"').Trim();
            }

            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                this.inspectFilePathTextBox.Text = dialog.FileName;
            }
        }

        private void ClearFileButtonClicked(object? sender, EventArgs e)
        {
            this.inspectFilePathTextBox.Clear();
        }

        private void OkButtonClicked(object? sender, EventArgs e)
        {
            if (!this.suppressTokenUpdates)
            {
                UpdateTokenFromDialog();
            }

            CloseHostDialog(DialogResult.OK);
        }

        private void CancelButtonClicked(object? sender, EventArgs e)
        {
            CloseHostDialog(DialogResult.Cancel);
        }

        private void ConfigureHostForm()
        {
            Form? hostForm = FindForm();
            if (hostForm == null)
            {
                return;
            }

            this.rootPanel.PerformLayout();
            PerformLayout();
            hostForm.PerformLayout();

            int nonClientWidth = Math.Max(0, hostForm.Width - hostForm.ClientSize.Width);
            int nonClientHeight = Math.Max(0, hostForm.Height - hostForm.ClientSize.Height);
            Size preferredContentSize = this.rootPanel.GetPreferredSize(Size.Empty);
            int desiredClientWidth = Math.Max(DialogMinimumWidth, preferredContentSize.Width + this.Padding.Horizontal);
            int desiredClientHeight = preferredContentSize.Height + this.Padding.Vertical;
            hostForm.MinimumSize = new Size(desiredClientWidth + nonClientWidth, desiredClientHeight + nonClientHeight);
            hostForm.ClientSize = new Size(desiredClientWidth, desiredClientHeight);
            hostForm.AcceptButton = this.okButton;
            hostForm.CancelButton = this.cancelButton;
        }

        private void CloseHostDialog(DialogResult dialogResult)
        {
            Form? hostForm = FindForm();
            if (hostForm == null)
            {
                return;
            }

            try
            {
                hostForm.DialogResult = dialogResult;
            }
            catch (InvalidOperationException)
            {
            }

            hostForm.Close();
        }

        private static void SelectChannel(ComboBox comboBox, ChannelComponent channel)
        {
            for (int i = 0; i < comboBox.Items.Count; i++)
            {
                if (comboBox.Items[i] is ChannelChoice choice && choice.Channel == channel)
                {
                    comboBox.SelectedIndex = i;
                    return;
                }
            }

            comboBox.SelectedIndex = 0;
        }

        private static ChannelComponent GetSelectedChannel(ComboBox comboBox, ChannelComponent fallback)
        {
            return comboBox.SelectedItem is ChannelChoice choice ? choice.Channel : fallback;
        }

        private sealed class ChannelChoice
        {
            public ChannelChoice(string displayName, ChannelComponent channel)
            {
                this.DisplayName = displayName;
                this.Channel = channel;
            }

            public string DisplayName { get; }

            public ChannelComponent Channel { get; }

            public override string ToString()
            {
                return this.DisplayName;
            }
        }
    }
}
