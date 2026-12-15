using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using DDD.BaseModels.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF extension points for DDD model configuration and interceptor
/// attachment. AddDddEntityFramework registers
/// services only — interceptors cannot be attached from service registration,
/// so consumers attach them on their own <c>AddDbContext</c> call:
/// <c>AddDbContext&lt;T&gt;((sp, o) =&gt; o.UseXxx(...).AddDddInterceptors(sp))</c>.</summary>
public static class DddEfServiceCollectionExtensions
{
    /// <summary>Attaches a <see cref="DddSaveChangesInterceptor"/> built from
    /// the <see cref="DddEntityFrameworkOptions"/> and <see cref="TimeProvider"/>
    /// resolvable from <paramref name="services"/>. When every feature flag
    /// is off this is a no-op (nothing attached). The interceptor is
    /// stateless/thread-safe because DbContextOptions are cached and shared;
    /// options and clock must be singletons.</summary>
    /// <param name="builder">The consumer's DbContext options builder.</param>
    /// <param name="services">The service provider passed to the consumer's AddDbContext lambda.</param>
    /// <returns>The builder, for chaining.</returns>
    public static DbContextOptionsBuilder AddDddInterceptors(
        this DbContextOptionsBuilder builder, IServiceProvider services)
    {
        var options = services.GetService<DddEntityFrameworkOptions>() ?? new DddEntityFrameworkOptions();
        if (!options.EnableAuditing && !options.EnableSoftDelete && !options.EnableConcurrencyToken)
            return builder;

        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        return builder.AddInterceptors(new DddSaveChangesInterceptor(options, clock));
    }

    /// <summary>Registers the EF adapter services bound to
    /// <typeparamref name="TContext"/>: the <see cref="DddEntityFrameworkOptions"/>
    /// singleton (from <paramref name="configure"/>), scoped
    /// <see cref="IUnitOfWork"/> and <see cref="ITransactionRunner"/>, and the
    /// open-generic <see cref="IRepository{T}"/> / <see cref="ICrudService{T}"/>
    /// pairs. Services only — interceptors are attached to the consumer's
    /// context via <see cref="AddDddInterceptors"/> on the AddDbContext call.
    /// Idempotent for the same <typeparamref name="TContext"/> (TryAdd-based,
    /// first registration wins). A second call with a different TContext throws
    /// <see cref="InvalidOperationException"/> naming both contexts: only one
    /// DDD EF context per service provider is supported.</summary>
    /// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional feature-flag configuration.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddDddEntityFramework<TContext>(
        this IServiceCollection services,
        Action<DddEntityFrameworkOptions>? configure = null)
        where TContext : DbContext
    {
        // One DDD EF context per provider: the DbContext forwarding registration
        // can only bind one context type. A second call with a different
        // TContext fails fast instead of silently keeping the first binding;
        // the same TContext stays idempotent (TryAdd below).
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(IUnitOfWork));
        if (existing?.ImplementationType is { IsGenericType: true } registeredType)
        {
            var registeredContext = registeredType.GetGenericArguments()[0];
            if (registeredContext != typeof(TContext))
            {
                throw new InvalidOperationException(
                    $"AddDddEntityFramework<{registeredContext.Name}>() has already been registered in this service collection. " +
                    "Only one DDD EF context per service provider is supported " +
                    $"(already registered: {registeredContext.FullName}; requested: {typeof(TContext).FullName}). " +
                    "Use a separate service provider per context.");
            }
        }

        if (services.All(d => d.ServiceType != typeof(DddEntityFrameworkOptions)))
        {
            var options = new DddEntityFrameworkOptions();
            configure?.Invoke(options);
            services.AddSingleton(options);
        }

        services.TryAddScoped<IUnitOfWork, EfUnitOfWork<TContext>>();
        services.TryAddScoped<ITransactionRunner, EfTransactionRunner<TContext>>();
        // Forward the abstract DbContext to TContext so the arity-1 adapter
        // implementations can be open-generic registered (Microsoft DI
        // requires equal generic arity; see EfRepository<TAggregate>).
        services.TryAddScoped<DbContext>(sp => sp.GetRequiredService<TContext>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped(typeof(IRepository<>), typeof(EfRepository<>)));
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped(typeof(ICrudService<>), typeof(EfCrudService<>)));

        return services;
    }

    /// <summary>Registers the DDD model conventions, normally from the
    /// consumer's <c>ConfigureConventions</c> override:
    /// <c>configurationBuilder.ConfigureDddConventions()</c>. Registers the
    /// <see cref="EntityId"/> ↔ <see cref="Guid"/> value converter with
    /// <c>ValueGeneratedNever</c>, ignores <see cref="IAggregateRoot.Events"/>,
    /// and marks <see cref="IHasConcurrencyToken.ConcurrencyToken"/> as a
    /// concurrency token on implementing entity types.</summary>
    /// <param name="configurationBuilder">The model configuration builder.</param>
    /// <returns>The builder, for chaining.</returns>
    public static ModelConfigurationBuilder ConfigureDddConventions(
        this ModelConfigurationBuilder configurationBuilder)
    {
        // Type-level converter registration must happen here (not only in a
        // convention): it stops EF from discovering EntityId as an entity type.
        configurationBuilder.Properties<EntityId>().HaveConversion<EntityIdValueConverter>();
        configurationBuilder.Conventions.Add(_ => new DddModelConvention());
        return configurationBuilder;
    }

    /// <summary>Adds <c>HasQueryFilter(e =&gt; !e.IsDeleted)</c> to every
    /// <see cref="ISoftDeletable"/> entity type in the model. Call from
    /// <c>OnModelCreating</c>; pair with <c>EnableSoftDelete</c> so deletes are
    /// converted instead of executed.</summary>
    /// <param name="modelBuilder">The model builder.</param>
    /// <returns>The builder, for chaining.</returns>
    public static ModelBuilder ApplyDddSoftDeleteFilters(this ModelBuilder modelBuilder)
    {
        var apply = typeof(DddEfServiceCollectionExtensions)
            .GetMethod(nameof(ApplySoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Static)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            if (typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
                apply.MakeGenericMethod(entityType.ClrType).Invoke(null, [modelBuilder]);
        }

        return modelBuilder;
    }

    private static void ApplySoftDeleteFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ISoftDeletable
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e => !e.IsDeleted);
    }

    /// <summary>Concrete converter EF can instantiate by type for the
    /// convention (the generic ValueConverter has no parameterless ctor).</summary>
    private sealed class EntityIdValueConverter : ValueConverter<EntityId, Guid>
    {
        public EntityIdValueConverter()
            : base(id => id.Value, guid => EntityId.Create(guid))
        {
        }
    }

    /// <summary>Property-added convention: EntityId converter + never-generated
    /// for EntityId properties; concurrency-token marking for
    /// IHasConcurrencyToken.ConcurrencyToken. Also the model convention that
    /// ignores IAggregateRoot.Events.</summary>
    private sealed class DddModelConvention : IPropertyAddedConvention, IModelInitializedConvention
    {
        public void ProcessPropertyAdded(
            IConventionPropertyBuilder propertyBuilder,
            IConventionContext<IConventionPropertyBuilder> context)
        {
            var metadata = propertyBuilder.Metadata;

            if (metadata.ClrType == typeof(EntityId))
            {
                propertyBuilder.ValueGenerated(ValueGenerated.Never);
            }

            if (typeof(IHasConcurrencyToken).IsAssignableFrom(metadata.DeclaringType.ClrType)
                && metadata.Name == nameof(IHasConcurrencyToken.ConcurrencyToken))
            {
                propertyBuilder.IsConcurrencyToken(true);
            }
        }

        public void ProcessModelInitialized(
            IConventionModelBuilder modelBuilder,
            IConventionContext<IConventionModelBuilder> context)
        {
            foreach (var entityType in modelBuilder.Metadata.GetEntityTypes()
                         .Where(t => typeof(IAggregateRoot).IsAssignableFrom(t.ClrType))
                         .ToList())
            {
                modelBuilder.Entity(entityType.ClrType)
                    ?.Ignore(nameof(IAggregateRoot.Events));
            }
        }
    }
}
