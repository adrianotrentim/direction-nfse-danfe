using System;
using System.IO;
using System.Runtime.InteropServices;
using DinkToPdf;
using DinkToPdf.Contracts;

namespace Direction.NFSe.Danfe;

public sealed class DanfePdfGenerator
{
    private static readonly IConverter _converter = CreateConverter();

    private static IConverter CreateConverter()
    {
        PreloadNativeLibrary();
        return new SynchronizedConverter(new PdfTools());
    }

    // No ASP.NET (.NET Framework) o diretório do processo é o do w3wp.exe e as DLLs gerenciadas
    // rodam de uma cópia (shadow copy), então o Windows não encontra a libwkhtmltox.dll na pasta bin.
    // Carregá-la antes pelo caminho completo faz o DllImport do DinkToPdf reutilizar o módulo já carregado.
    private static void PreloadNativeLibrary()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        const string fileName = "libwkhtmltox.dll";

        var candidates = new[]
        {
            AppDomain.CurrentDomain.RelativeSearchPath,
            AppDomain.CurrentDomain.BaseDirectory,
            GetOriginalAssemblyDirectory()
        };

        foreach (var directory in candidates)
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            foreach (var dir in directory!.Split(';'))
            {
                var fullDir = Path.IsPathRooted(dir) ? dir : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, dir);
                var path = Path.Combine(fullDir, fileName);
                if (File.Exists(path) && LoadLibrary(path) != IntPtr.Zero)
                    return;
            }
        }
    }

    private static string? GetOriginalAssemblyDirectory()
    {
        try
        {
#pragma warning disable SYSLIB0012 // CodeBase aponta para o local original mesmo com shadow copy
            var codeBase = typeof(DanfePdfGenerator).Assembly.CodeBase;
#pragma warning restore SYSLIB0012
            if (string.IsNullOrEmpty(codeBase))
                return null;

            return Path.GetDirectoryName(new Uri(codeBase).LocalPath);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    public byte[] Generate(string html)
    {
        return GenerateInternal(html);
    }

    private static byte[] GenerateInternal(string html)
    {
        var document = new HtmlToPdfDocument
        {
            GlobalSettings =
            {
                PaperSize = PaperKind.A4,
                Orientation = Orientation.Portrait,
                Margins = new MarginSettings
                {
                    Top = 0,
                    Bottom = 0,
                    Left = 0,
                    Right = 0
                }
            },
            Objects =
            {
                new ObjectSettings
                {
                    HtmlContent = html,
                    WebSettings =
                    {
                        DefaultEncoding = "utf-8",
                        LoadImages = true,
                        Background = true,
                        EnableIntelligentShrinking = false,
                        PrintMediaType = true
                    }
                }
            }
        };

        return _converter.Convert(document);
    }
}
