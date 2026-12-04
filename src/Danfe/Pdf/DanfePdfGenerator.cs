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

    private const string NativeFileName = "libwkhtmltox.dll";

    // No ASP.NET (.NET Framework) o diretório do processo é o do w3wp.exe e as DLLs gerenciadas
    // rodam de uma cópia (shadow copy), então o Windows não encontra a libwkhtmltox.dll na pasta bin.
    // Carregá-la antes pelo caminho completo faz o DllImport do DinkToPdf reutilizar o módulo já carregado.
    //
    // DLLs nativas não entram no shadow copy: carregar direto da bin deixaria o arquivo travado
    // enquanto o processo (w3wp) estiver vivo, impedindo publicações. Por isso a DLL é copiada para
    // uma pasta temporária (uma por versão do arquivo) e carregada de lá, deixando a bin livre.
    private static void PreloadNativeLibrary()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        var source = FindNativeLibrary();
        if (source == null)
            return;

        var shadow = TryCreateShadowCopy(source);
        if (shadow != null && LoadLibrary(shadow) != IntPtr.Zero)
            return;

        // Fallback: carrega da origem (trava o arquivo, mas mantém a geração funcionando).
        LoadLibrary(source);
    }

    private static string? FindNativeLibrary()
    {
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
                if (string.IsNullOrWhiteSpace(dir))
                    continue;

                var fullDir = Path.IsPathRooted(dir) ? dir : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, dir);
                var path = Path.Combine(fullDir, NativeFileName);
                if (File.Exists(path))
                    return path;
            }
        }

        return null;
    }

    private static string? TryCreateShadowCopy(string source)
    {
        try
        {
            var info = new FileInfo(source);
            // Pasta identificada por tamanho + data da DLL: se a DLL mudar, uma nova cópia é criada.
            var version = info.Length.ToString("x") + "_" + info.LastWriteTimeUtc.Ticks.ToString("x");
            var targetDir = Path.Combine(Path.GetTempPath(), "Direction.NFSe.Danfe", version);
            var target = Path.Combine(targetDir, NativeFileName);

            if (File.Exists(target) && new FileInfo(target).Length == info.Length)
                return target;

            Directory.CreateDirectory(targetDir);

            // Copia para um nome temporário e renomeia, evitando que outro processo
            // (ex.: reciclagem sobreposta do pool) carregue um arquivo copiado pela metade.
            var temp = Path.Combine(targetDir, Guid.NewGuid().ToString("N") + ".tmp");
            File.Copy(source, temp, true);
            try
            {
                File.Move(temp, target);
            }
            catch (IOException)
            {
                // Outro processo já criou a cópia ao mesmo tempo.
                TryDelete(temp);
            }

            return File.Exists(target) ? target : null;
        }
        catch
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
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
