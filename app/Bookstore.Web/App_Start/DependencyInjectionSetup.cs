// DependencyInjectionSetup.cs
// Refactored for ASP.NET Core + Autofac.
// IAppBuilder dependency removed.  All registrations have been moved to the
// BookstoreModule Autofac module defined in Program.cs, which is wired into
// the host via builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory())
// and builder.Host.ConfigureContainer<ContainerBuilder>().
//
// This file is retained for reference only.  No code in this file is called
// at runtime; the actual registrations live in BookstoreModule (Program.cs).
//
// Original registrations preserved below as documentation of what was migrated:
//
//   builder.RegisterType<BookService>().As<IBookService>();
//   builder.RegisterType<OrderService>().As<IOrderService>();
//   builder.RegisterType<ReferenceDataService>().As<IReferenceDataService>();
//   builder.RegisterType<OfferService>().As<IOfferService>();
//   builder.RegisterType<CustomerService>().As<ICustomerService>();
//   builder.RegisterType<AddressService>().As<IAddressService>();
//   builder.RegisterType<ShoppingCartService>().As<IShoppingCartService>();
//   builder.RegisterType<ImageResizeService>().As<IImageResizeService>();
//   builder.RegisterType<ApplicationDbContext>().WithParameter("connectionString", ...).InstancePerLifetimeScope();
//   builder.RegisterType<CustomerRepository>().As<ICustomerRepository>();
//   builder.RegisterType<AddressRepository>().As<IAddressRepository>();
//   builder.RegisterType<BookRepository>().As<IBookRepository>();
//   builder.RegisterType<OfferRepository>().As<IOfferRepository>();
//   builder.RegisterType<ShoppingCartRepository>().As<IShoppingCartRepository>();
//   builder.RegisterType<OrderRepository>().As<IOrderRepository>();
//   builder.RegisterType<ReferenceDataRepository>().As<IReferenceDataRepository>();
//   builder.RegisterGeneric(typeof(PaginatedList<>)).As(typeof(IPaginatedList<>)).InstancePerLifetimeScope();
//   -- File service (local / S3) and image validation service (local / Rekognition)
//      registered conditionally based on Services/FileService and
//      Services/ImageValidationService configuration keys.
//   -- LocalAuthenticationMiddleware registered when Services/Authentication != "aws".
//
// NOTE: InstancePerRequest() has been replaced with InstancePerLifetimeScope()
//       throughout, as InstancePerRequest() is an Autofac.Integration.Mvc concept
//       that does not exist in ASP.NET Core.  InstancePerLifetimeScope() provides
//       equivalent per-HTTP-request scoping when used with the Autofac
//       ASP.NET Core integration.

namespace Bookstore.Web
{
    // Intentionally empty — all DI registrations live in BookstoreModule in Program.cs.
    internal static class DependencyInjectionSetup { }
}
