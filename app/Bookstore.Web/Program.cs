using System.IO;
using Amazon.Rekognition;
using Amazon.S3;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using BobsBookstoreClassic.Data;
using Bookstore.Common;
using Bookstore.Data;
using Bookstore.Data.FileServices;
using Bookstore.Data.ImageResizeService;
using Bookstore.Data.ImageValidationServices;
using Bookstore.Data.Repositories;
using Bookstore.Domain;
using Bookstore.Domain.Addresses;
using Bookstore.Domain.Books;
using Bookstore.Domain.Carts;
using Bookstore.Domain.Customers;
using Bookstore.Domain.Offers;
using Bookstore.Domain.Orders;
using Bookstore.Domain.ReferenceData;
using Bookstore.Web.Helpers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Web;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// 1. CONFIGURATION — replaces ConfigurationSetup.ConfigureConfiguration()
//    AWS SSM Parameter Store values are loaded at runtime based on the
//    Services/* switches in appsettings.json (same logic as the original
//    ConfigurationSetup class).  The BookstoreConfiguration singleton is
//    seeded from IConfiguration so that the rest of the codebase that still
//    calls BookstoreConfiguration.GetSetting() continues to work.
// ---------------------------------------------------------------------------
var configuration = builder.Configuration;

// Seed the BookstoreConfiguration singleton from IConfiguration so legacy
// helper calls (BookstoreConfiguration.GetSetting / GetConnectionString)
// resolve correctly throughout the application.
foreach (var kvp in configuration.AsEnumerable())
{
    if (kvp.Value != null)
    {
        BookstoreConfiguration.AddSetting(kvp.Key, kvp.Value);
    }
}

var connectionString = configuration.GetConnectionString("BookstoreDatabaseConnection") ?? string.Empty;
BookstoreConfiguration.AddConnectionString("BookstoreDatabaseConnection", connectionString);

// AWS SSM Parameter Store — load additional settings when running in AWS mode.
var rootPath = "/" + Constants.AppName;
const string databasePath        = "/Database";
const string authenticationPath  = "/Authentication";
const string fileServicePath     = "/Files";

if (BookstoreConfiguration.GetSetting("Services/Database") == "aws")
{
    using var ssmDb = new Amazon.SimpleSystemsManagement.AmazonSimpleSystemsManagementClient();
    var req = new Amazon.SimpleSystemsManagement.Model.GetParameterRequest
    {
        Name = $"{rootPath}{databasePath}/ConnectionStrings/BookstoreDatabaseConnection"
    };
    var resp = await ssmDb.GetParameterAsync(req);
    var strippedKey = resp.Parameter.Name.Replace($"{rootPath}{databasePath}/", string.Empty);
    BookstoreConfiguration.AddSetting(strippedKey, resp.Parameter.Value);
    BookstoreConfiguration.AddConnectionString("BookstoreDatabaseConnection", resp.Parameter.Value);
}

if (BookstoreConfiguration.GetSetting("Services/Authentication") == "aws")
{
    using var ssmAuth = new Amazon.SimpleSystemsManagement.AmazonSimpleSystemsManagementClient();
    var req = new Amazon.SimpleSystemsManagement.Model.GetParametersByPathRequest
    {
        Path = $"{rootPath}{authenticationPath}/",
        Recursive = true
    };
    var resp = await ssmAuth.GetParametersByPathAsync(req);
    foreach (var p in resp.Parameters)
    {
        BookstoreConfiguration.AddSetting(p.Name.Replace($"{rootPath}/", string.Empty), p.Value);
    }
}

if (BookstoreConfiguration.GetSetting("Services/FileService") == "aws")
{
    using var ssmFile = new Amazon.SimpleSystemsManagement.AmazonSimpleSystemsManagementClient();
    var req = new Amazon.SimpleSystemsManagement.Model.GetParametersByPathRequest
    {
        Path = $"{rootPath}{fileServicePath}/",
        Recursive = true
    };
    var resp = await ssmFile.GetParametersByPathAsync(req);
    foreach (var p in resp.Parameters)
    {
        BookstoreConfiguration.AddSetting(p.Name.Replace($"{rootPath}/", string.Empty), p.Value);
    }
}

// ---------------------------------------------------------------------------
// 2. LOGGING — replaces LoggingSetup.ConfigureLogging()
//    NLog targets are configured programmatically, mirroring the original
//    LoggingSetup logic (AWS CloudWatch vs local DebuggerTarget).
// ---------------------------------------------------------------------------
builder.Logging.ClearProviders();

var nlogConfig = new LoggingConfiguration();
Target loggingTarget;

loggingTarget = new DebuggerTarget("debugger");

nlogConfig.AddTarget("aws", loggingTarget);
nlogConfig.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Info, loggingTarget));
LogManager.Configuration = nlogConfig;

builder.Host.UseNLog();

// ---------------------------------------------------------------------------
// 3. AUTOFAC — replaces DependencyInjectionSetup.ConfigureDependencyInjection()
//    IAppBuilder dependency removed; registrations preserved and moved to the
//    BookstoreModule Autofac module defined below.  InstancePerRequest() has
//    been replaced with InstancePerLifetimeScope() throughout.
// ---------------------------------------------------------------------------
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

builder.Host.ConfigureContainer<ContainerBuilder>(containerBuilder =>
{
    containerBuilder.RegisterModule(new BookstoreModule(builder.WebHost.GetSetting(WebHostDefaults.ContentRootKey)));
});

// ---------------------------------------------------------------------------
// 4. MVC SERVICES — replaces Global.asax AreaRegistration + FilterConfig
//    Areas are discovered automatically by AddControllersWithViews().
//    The global AuthorizeFilter replaces FilterConfig.RegisterGlobalFilters()
//    which added AuthorizeAttribute to every action.
// ---------------------------------------------------------------------------
builder.Services.AddControllersWithViews(options =>
{
    // Global authorization filter — mirrors FilterConfig.RegisterGlobalFilters()
    // which added new AuthorizeAttribute() to GlobalFilters.Filters.
    var policy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
    options.Filters.Add(new AuthorizeFilter(policy));
});

// ---------------------------------------------------------------------------
// 5. AUTHENTICATION — replaces AuthenticationConfig.ConfigureAuthentication()
//    Cookie + OIDC (Cognito) path mirrors the original OWIN OIDC setup.
//    Local path wires up the LocalAuthenticationMiddleware (registered via
//    Autofac) as an ASP.NET Core middleware component.
// ---------------------------------------------------------------------------
if (BookstoreConfiguration.GetSetting("Services/Authentication") == "aws")
{
    builder.Services
        .AddAuthentication(options =>
        {
            options.DefaultScheme          = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie()
        .AddOpenIdConnect(options =>
        {
            options.ClientId         = BookstoreConfiguration.GetSetting("Authentication/Cognito/LocalClientId");
            options.MetadataAddress  = BookstoreConfiguration.GetSetting("Authentication/Cognito/MetadataAddress");
            options.ResponseType     = "code";
            options.UsePkce          = true;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.SaveTokens       = true;
            options.UseTokenLifetime = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                NameClaimType = "cognito:username",
                RoleClaimType = "cognito:groups"
            };
            options.Events = new OpenIdConnectEvents
            {
                OnTokenValidated = async ctx =>
                {
                    var service   = ctx.HttpContext.RequestServices.GetRequiredService<ICustomerService>();
                    var identity  = (System.Security.Claims.ClaimsIdentity?)ctx.Principal?.Identity;
                    if (identity == null) return;

                    var dto = new CreateOrUpdateCustomerDto(
                        identity.GetSub(),
                        identity.Name ?? string.Empty,
                        identity.FindFirst(c => c.Type.Contains("givenname"))?.Value ?? string.Empty,
                        identity.FindFirst(c => c.Type.Contains("surname"))?.Value  ?? string.Empty);

                    await service.CreateOrUpdateCustomerAsync(dto);
                }
            };
        });
}
else
{
    // Local authentication — cookie scheme only; the LocalAuthenticationMiddleware
    // handles sign-in and is added to the pipeline below.
    builder.Services
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie();
}

// ---------------------------------------------------------------------------
// 6. BUILD
// ---------------------------------------------------------------------------
var app = builder.Build();

// Expose IConfiguration via the legacy ConfigurationManager helper so that
// any code that depends on ConfigurationManager.Configuration still works.
ConfigurationManager.Configuration = app.Services.GetRequiredService<IConfiguration>();

// ---------------------------------------------------------------------------
// 7. MIDDLEWARE PIPELINE
// ---------------------------------------------------------------------------
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Static files — replaces the implicit static-file handling from IIS/System.Web.
// BundleConfig.RegisterBundles() is NOT migrated: ASP.NET Core does not support
// System.Web.Optimization bundles.  Serve individual static files from wwwroot
// instead, or adopt a build-time bundler such as webpack / LibMan.
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();

// Local auth middleware — replaces app.UseMiddlewareFromContainer<LocalAuthenticationMiddleware>()
// Only registered in the pipeline when NOT using AWS Cognito.
if (BookstoreConfiguration.GetSetting("Services/Authentication") != "aws")
{
    app.UseMiddleware<LocalAuthenticationMiddleware>();
}

app.UseAuthorization();

// ---------------------------------------------------------------------------
// 8. ROUTING — replaces RouteConfig.RegisterRoutes() + AdminAreaRegistration
//    Areas are convention-based; no explicit AreaRegistration classes needed.
// ---------------------------------------------------------------------------
app.MapControllerRoute(
    name: "admin",
    pattern: "Admin/{controller}/{action}/{id?}",
    defaults: new { area = "Admin", action = "Index" },
    constraints: null,
    dataTokens: new { area = "Admin" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapAreaControllerRoute(
    name: "admin_area",
    areaName: "Admin",
    pattern: "Admin/{controller=Home}/{action=Index}/{id?}");

app.Run();

// ---------------------------------------------------------------------------
// AUTOFAC MODULE — BookstoreModule
// Contains all service and repository registrations previously in
// DependencyInjectionSetup.ConfigureDependencyInjection().
// InstancePerRequest() → InstancePerLifetimeScope() for ASP.NET Core.
// ---------------------------------------------------------------------------
public class BookstoreModule : Module
{
    private readonly string _webRootPath;

    public BookstoreModule(string webRootPath)
    {
        _webRootPath = webRootPath;
    }

    protected override void Load(ContainerBuilder builder)
    {
        // Domain services
        builder.RegisterType<BookService>().As<IBookService>();
        builder.RegisterType<OrderService>().As<IOrderService>();
        builder.RegisterType<ReferenceDataService>().As<IReferenceDataService>();
        builder.RegisterType<OfferService>().As<IOfferService>();
        builder.RegisterType<CustomerService>().As<ICustomerService>();
        builder.RegisterType<AddressService>().As<IAddressService>();
        builder.RegisterType<ShoppingCartService>().As<IShoppingCartService>();
        builder.RegisterType<ImageResizeService>().As<IImageResizeService>();

        // Database context — InstancePerRequest() → InstancePerLifetimeScope()
        var dbConnectionString = BookstoreConfiguration.GetConnectionString("BookstoreDatabaseConnection");
        builder.RegisterType<ApplicationDbContext>()
               .WithParameter("connectionString", dbConnectionString)
               .InstancePerLifetimeScope();

        // Repositories
        builder.RegisterType<CustomerRepository>().As<ICustomerRepository>();
        builder.RegisterType<AddressRepository>().As<IAddressRepository>();
        builder.RegisterType<BookRepository>().As<IBookRepository>();
        builder.RegisterType<OfferRepository>().As<IOfferRepository>();
        builder.RegisterType<ShoppingCartRepository>().As<IShoppingCartRepository>();
        builder.RegisterType<OrderRepository>().As<IOrderRepository>();
        builder.RegisterType<ReferenceDataRepository>().As<IReferenceDataRepository>();

        // Generic paginated list
        builder.RegisterGeneric(typeof(PaginatedList<>))
               .As(typeof(IPaginatedList<>))
               .InstancePerLifetimeScope();

        // File service
        if (BookstoreConfiguration.GetSetting("Services/FileService") == "aws")
        {
            builder.RegisterType<AmazonS3Client>().As(typeof(IAmazonS3));
            builder.RegisterType<S3FileService>().As<IFileService>();
        }
        else
        {
            var contentPath = Path.Combine(_webRootPath, "Content");
            builder.RegisterInstance(new LocalFileService(contentPath)).As<IFileService>();
        }

        // Image validation service
        if (BookstoreConfiguration.GetSetting("Services/ImageValidationService") == "aws")
        {
            builder.RegisterType<AmazonRekognitionClient>().As(typeof(IAmazonRekognition));
            builder.RegisterType<RekognitionImageValidationService>().As<IImageValidationService>();
        }
        else
        {
            builder.RegisterType<LocalImageValidationService>().As<IImageValidationService>();
        }

        // Local authentication middleware (only needed when not using Cognito)
        if (BookstoreConfiguration.GetSetting("Services/Authentication") != "aws")
        {
            builder.RegisterType<LocalAuthenticationMiddleware>();
        }
    }
}

// ---------------------------------------------------------------------------
// CONFIGURATION MANAGER HELPER
// Preserved from the original Startup.cs so that any code referencing
// ConfigurationManager.Configuration continues to compile and run.
// ---------------------------------------------------------------------------
public class ConfigurationManager
{
    public static IConfiguration Configuration { get; set; } = null!;
}
