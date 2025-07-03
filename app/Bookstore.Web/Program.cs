
    using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;

    namespace Bookstore
    {
        public class Program
        {
        public static void Main(string[] args)
        {
            // Setup for Bundle configuration will be handled by wwwroot and bundling middleware

                var builder = WebApplication.CreateBuilder(args);

                // Add connection string for Entity Framework 6
                builder.Services.AddScoped<System.Data.Entity.DbContext>(provider =>
                    new System.Data.Entity.DbContext(builder.Configuration.GetConnectionString("BookstoreDatabaseConnection") ??
                    "name=BookstoreDatabaseConnection"));

                // Store configuration in static ConfigurationManager
                ConfigurationManager.Configuration = builder.Configuration;

                // Add services to the container (formerly ConfigureServices)
                builder.Services.AddControllersWithViews()
                    .AddViewOptions(options =>
                    {
                        // Transfer settings from web.config appSettings
                        options.HtmlHelperOptions.ClientValidationEnabled =
                            bool.Parse(builder.Configuration["ClientValidationEnabled"] ?? "true");
                    });

                // Register area, filters, routes, and bundles
                builder.Services.AddMvc()
                    .AddMvcOptions(options =>
                    {
                        // Add global filters here if needed
                    });

                // Add other services
                builder.Services.AddLogging(loggingBuilder =>
                {
                    loggingBuilder.AddConsole();
                    loggingBuilder.AddDebug();
                });

                // Entity Framework 6 doesn't need specific configuration in ASP.NET Core

                // Add service configurations from appSettings
                var environment = builder.Configuration["Environment"] ?? "Development";
                var authService = builder.Configuration["Services/Authentication"] ?? "local";
                var dbService = builder.Configuration["Services/Database"] ?? "local";
                var fileService = builder.Configuration["Services/FileService"] ?? "local";
                var imageValidationService = builder.Configuration["Services/ImageValidationService"] ?? "local";
                var loggingService = builder.Configuration["Services/LoggingService"] ?? "local";

                // Configure services based on settings
                if (fileService == "aws")
                {
                    // Add AWS file service configuration
                    builder.Services.AddOptions<FileServiceOptions>()
                        .Configure(options =>
                        {
                            options.BucketName = builder.Configuration["Files/BucketName"];
                            options.CloudFrontDomain = builder.Configuration["Files/CloudFrontDomain"];
                        });
                }

                // Configure authentication services
                if (authService == "aws")
                {
                    // Add AWS Cognito authentication configuration
                    builder.Services.AddAuthentication()
                        .AddCookie()
                        .AddOpenIdConnect(options =>
                        {
                            options.ClientId = builder.Environment.IsDevelopment()
                                ? builder.Configuration["Authentication/Cognito/LocalClientId"]
                                : builder.Configuration["Authentication/Cognito/AppRunnerClientId"];
                            options.MetadataAddress = builder.Configuration["Authentication/Cognito/MetadataAddress"];
                            // Additional Cognito configuration would go here
                        });
                }

                //Added Services
                
                // Add configuration sources
                builder.Configuration.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
                builder.Configuration.AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true);
                builder.Configuration.AddEnvironmentVariables();

                var app = builder.Build();

                // Configure the HTTP request pipeline (formerly Configure method)
                if (app.Environment.IsDevelopment() || app.Configuration["Environment"] == "Development")
                {
                    app.UseDeveloperExceptionPage();
                }
                else
                {
                    app.UseExceptionHandler("/Home/Error");
                    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
                    app.UseHsts();
                }
                
                app.UseHttpsRedirection();
                app.UseStaticFiles();
                
                //Added Middleware

                // Global error handling (replacing Application_Error)
                app.Use(async (context, next) =>
                {
                    try
                    {
                        await next();
                    }
                    catch (Exception ex)
                    {
                        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
                        logger.LogError(ex, "An unhandled exception occurred");
                        throw;
                    }
                });

                app.UseRouting();
                
                app.UseAuthorization();
                
                // Register areas (replacing AreaRegistration.RegisterAllAreas())
                app.MapControllerRoute(
                    name: "areas",
                    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}"
                );

                // Default route (replacing RouteConfig.RegisterRoutes)
                app.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}");
                
                app.Run();
            }
        }
        
        public class ConfigurationManager
        {
            public static IConfiguration Configuration { get; set; }
        }

        public class FileServiceOptions
        {
            public string BucketName { get; set; }
            public string CloudFrontDomain { get; set; }
        }
    }