Set-Location $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /out:..\GalleryWatch-1.9.1.exe /r:..\Microsoft.Web.WebView2.Core.dll /r:..\Microsoft.Web.WebView2.WinForms.dll /r:System.Security.dll App.cs Queue.cs Cookies.cs Integrated.cs Settings.cs
Set-Location (Split-Path $PSScriptRoot -Parent)


