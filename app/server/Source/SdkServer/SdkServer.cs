using KianaBH.SdkServer.Utils;
using KianaBH.Util;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace KianaBH.SdkServer;

public class SdkServer
{
    public static void Main(string[] args)
    {
        BuildWebHost(args).Start();
    }

    private static IWebHost BuildWebHost(string[] args)
    {
        var builder = WebHost.CreateDefaultBuilder(args)
            .UseStartup<Startup>()
            .ConfigureLogging((_, logging) => { logging.ClearProviders(); });

        // ---- HTTP + HTTPS 直连（对齐 9.2：去掉 mitmproxy，客户端直接连本机）----
        // hosts 把各域名指到 127.0.0.1，客户端 https 请求落到 HttpsPort（443）。
        // 证书用 Config/Keys/leaf.pfx（BH3 Local Test CA 签发，该 CA 已在系统受信任根）。
        var http = ConfigManager.Config.HttpServer;
        var urls = http.GetBindDisplayAddress();

        if (http.HttpsPort > 0)
        {
            var certPath = http.CertPath;
            if (!Path.IsPathRooted(certPath))
                certPath = Path.Combine(AppContext.BaseDirectory, certPath);

            if (File.Exists(certPath))
            {
                try
                {
                    var cert = new X509Certificate2(certPath, http.CertPassword);
                    builder.ConfigureKestrel(o =>
                    {
                        o.ConfigureHttpsDefaults(h => h.ServerCertificate = cert);
                    });
                    urls += ";" + http.GetHttpsBindDisplayAddress();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[HttpServer] 加载 HTTPS 证书失败: " + ex.Message);
                }
            }
            else
            {
                Console.WriteLine("[HttpServer] 找不到 HTTPS 证书: " + certPath);
            }
        }

        builder.UseUrls(urls);
        return builder.Build();
    }
}

public class Startup
{
    public static void Configure(IApplicationBuilder app, IWebHostEnvironment env)
    {
        if (env.IsDevelopment()) app.UseDeveloperExceptionPage();

        app.UseRouting();
        app.UseCors("AllowAll");
        app.UseAuthorization();
        app.UseMiddleware<RequestLoggingMiddleware>();

        // ---- 静态资源目录（对齐 9.2）----
        // 客户端请求 /asset_bundle/usa01/1.1/data/editor_compressed/DataVersion.unity3d
        // 这类清单/资源，直接从 StaticPath 下的同名文件读取。
        // 这样就不用把 hosts 指向公网 CDN，也不必每次走代理缓存。
        var staticPath = ConfigManager.Config.Path.StaticPath;
        if (string.IsNullOrWhiteSpace(staticPath))
            staticPath = "Static";
        if (!Path.IsPathRooted(staticPath))
            staticPath = Path.Combine(AppContext.BaseDirectory, staticPath);
        Directory.CreateDirectory(staticPath);

        // 请求路径没有 .unity3d 后缀时，自动补一次再找文件
        // （客户端对部分资源只发不带后缀的路径）
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            {
                var value = context.Request.Path.Value;
                if (!string.IsNullOrEmpty(value) && value.Length > 1)
                {
                    var rel = value.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    if (!rel.Contains(".."))
                    {
                        var candidate = Path.Combine(staticPath, rel);
                        if (!File.Exists(candidate) && !Directory.Exists(candidate) &&
                            File.Exists(candidate + ".unity3d"))
                        {
                            context.Request.Path = value + ".unity3d";
                        }
                    }
                }
            }
            await next();
        });

        // ServeUnknownFileTypes：.unity3d / .xmf / .status 都是未知扩展名，
        // 不打开这个开关会被 StaticFiles 拒绝（404）。
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(staticPath),
            RequestPath = "",
            ServeUnknownFileTypes = true,
            DefaultContentType = "application/octet-stream"
        });

        app.UseEndpoints(endpoints => { endpoints.MapControllers(); });
    }

    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddCors(options =>
        {
            options.AddPolicy("AllowAll",
                builder => { builder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader(); });
        });
        services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            });
        services.AddSingleton<Logger>(_ => new Logger("HttpServer"));
    }
}
