# 法线 Z 重建 Paint.NET 插件

这是一个适用于 Paint.NET 的法线贴图辅助插件，用于根据 X/Y 法线通道重建 Z 通道，并可在预览画面上显示 DDS 或常见图片文件的文件头信息。

## 版本

- 插件版本：1.0.0
- 适用 Paint.NET 版本：5.1.12
- 目标框架：net9.0-windows

## 功能

- 根据所选 X/Y 输入通道重建法线 Z 通道。
- 可选择将 Z 输出到 R/G/B/A 任意通道。
- 可选文件头覆盖层，显示 DDS、PNG、JPG、TGA、BMP 等文件的基础信息。
- 中文配置界面。
- 附带自动安装脚本。

## 安装

下载 GitHub Release 中的 `NormalZRebuildPlugin-v1.0-Paint.NET-5.1.12.zip`，解压后运行：

```bat
Install_NormalZRebuildPlugin.bat
```

安装完成后重启 Paint.NET。插件会显示为“法线 Z 重建”。

也可以手动复制以下文件到 Paint.NET 的 `Effects` 目录：

- `NormalZRebuildPlugin.dll`
- `NormalZRebuildPlugin.deps.json`

## 构建

构建时 `PdnRoot` 需要指向本机 Paint.NET 5.1.12 安装目录。项目会优先尝试 `C:\Program Files\paint.net`，也可以手动指定：

```powershell
dotnet build .\NormalZRebuildPlugin.csproj -c Release -p:PdnRoot="C:\Program Files\paint.net"
```

输出目录：

```text
bin\Release\net9.0-windows
```

## 发布包内容

- `NormalZRebuildPlugin.dll`
- `NormalZRebuildPlugin.deps.json`
- `Install_NormalZRebuildPlugin.bat`
- `Install_NormalZRebuildPlugin.ps1`
- `RELEASE_NOTES.txt`

## License

MIT License. 参见 [LICENSE](LICENSE)。
