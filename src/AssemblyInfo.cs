using System.Runtime.Versioning;

// 告诉运行时"这是给 .NET Framework 4.8 编译的"。
// 不加这一行，.NET 会按旧版行为处理路径（阻塞超长路径、不认 \\?\ 前缀），
// 安装新版 VS Code 时会因为树里有 200+ 字符的深层文件而报"路径中具有非法字符"。
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
