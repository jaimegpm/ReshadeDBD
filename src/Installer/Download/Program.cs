using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;

namespace ReshadeDBD.Installer;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "folder") InstallFolder.Validate(args[1]);
            else if (args.Length == 2 && args[0] == "download") await DownloadAsync(args[1]);
            else if (args.Length == 3 && args[0] == "install") InstallFolder.Install(args[1], args[2]);
            else return 2;
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex switch
            {
                OperationCanceledException => "The connection timed out. Please try again.",
                HttpRequestException => "Could not connect to GitHub. Check your internet connection and try again.",
                _ => ex.Message
            });
            return 1;
        }
    }

    private static async Task DownloadAsync(string destination)
    {
        var repo = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "UpdateRepository").Value;
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ReshadeDBD-Installer/1.0");
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        await ReleaseDownload.FetchAsync(client, repo, destination);
    }
}
