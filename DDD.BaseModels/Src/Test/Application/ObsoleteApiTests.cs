using DDD.BaseModels;
using DDD.BaseModels.Application;
using DDD.BaseModels.EntityFrameworkCore;
using DDD.BaseModels.Service;
using Xunit;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Reflection over the legacy (obsolete) surface is the point of this file; scoped here only.

namespace Test.Application;

/// <summary>Phase 3 contract: exactly the proposal §3 "Obsolete Phase 3" types/members
/// carry [Obsolete] (warning, custom diagnostic id, replacement named), and
/// everything that stays in 2.0 carries none. Mirrors the migration table.</summary>
public class ObsoleteApiTests
{
    public static TheoryData<Type, string, string> ObsoleteTypes => new()
    {
        { typeof(IBaseCud<,>), "DDDOBS001", "IUnitOfWork" },
        { typeof(IFluentCud<,>), "DDDOBS001", "IUnitOfWork" },
        { typeof(IFluentCudOperation<,>), "DDDOBS001", "Dispatch" },
        { typeof(CudTransactionOptions), "DDDOBS001", "TransactionOptions" },
        { typeof(PipelineExtensions), "DDDOBS002", "IUnitOfWork" },
    };

    [Theory]
    [MemberData(nameof(ObsoleteTypes))]
    public void ObsoleteTypes_CarryWarningWithIdAndReplacement(Type type, string diagnosticId, string replacement)
    {
        var attribute = type.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false)
            .Cast<ObsoleteAttribute>()
            .FirstOrDefault();

        Assert.NotNull(attribute);
        Assert.False(attribute!.IsError);
        Assert.Equal(diagnosticId, attribute.DiagnosticId);
        Assert.Contains(replacement, attribute.Message);
        Assert.Contains("See README: Migrating from IBaseCud", attribute.Message);
    }

    [Fact]
    public void ObsoleteMembers_OnDddConfig_CarryRegistrationDiagnostic()
    {
        var addServices = typeof(DddConfig).GetMethod(nameof(DddConfig.AddDDDBaseServices))!
            .GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false)
            .Cast<ObsoleteAttribute>()
            .Single();
        Assert.False(addServices.IsError);
        Assert.Equal("DDDOBS003", addServices.DiagnosticId);
        Assert.Contains("AddDddEntityFramework", addServices.Message);

        var configEvents = typeof(DddConfig).GetMethod(nameof(DddConfig.ConfigDDDEvents))!
            .GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false)
            .Cast<ObsoleteAttribute>()
            .Single();
        Assert.False(configEvents.IsError);
        Assert.Equal("DDDOBS003", configEvents.DiagnosticId);
        Assert.Contains("AddDddBase", configEvents.Message);
    }

    [Fact]
    public void ObsoleteTypes_DoNotDoubleMarkTheirMembers()
    {
        var insert = typeof(IBaseCud<,>).GetMethods().First(m => m.Name == "InsertAsync");
        Assert.Empty(insert.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false));

        var dispatch = typeof(IFluentCudOperation<,>).GetMethods().First(m => m.Name == "DispatchEvent");
        Assert.Empty(dispatch.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false));
    }

    public static TheoryData<Type> StaysInTwoPointZero => new()
    {
        typeof(BaseEntity),
        typeof(EntityId),
        typeof(ValueObject<>),
        typeof(AggregateRootBase),
        typeof(IAggregateRoot),
        typeof(IDomainEvent),
        typeof(IDomainEventHandler<>),
        typeof(IDomainEventDispatcher),
        typeof(DomainEventDispatcher),
        typeof(IAuditable),
        typeof(ISoftDeletable),
        typeof(IHasConcurrencyToken),
        typeof(Result),
        typeof(Result<>),
        typeof(Error),
        typeof(ErrorKind),
        typeof(DomainEventDispatchException),
        typeof(IUnitOfWork),
        typeof(ITransactionRunner),
        typeof(TransactionOptions),
        typeof(IRepository<>),
        typeof(ICrudService<>),
        typeof(EfUnitOfWork<>),
        typeof(EfTransactionRunner<>),
        typeof(EfRepository<,>),
        typeof(EfRepository<>),
        typeof(EfCrudService<,>),
        typeof(EfCrudService<>),
        typeof(DddEntityFrameworkOptions),
        typeof(DddSaveChangesInterceptor),
        typeof(QueryExtension),
        typeof(SpecificationEvaluator),
        typeof(ISpecification<>),
        typeof(BaseSpecification<>),
        typeof(PaginationResult<>),
        typeof(PaginationExtension),
        typeof(DtoBuilder<>),
    };

    [Theory]
    [MemberData(nameof(StaysInTwoPointZero))]
    public void StaysInTwoPointZero_CarryNoObsoleteAttribute(Type type)
    {
        Assert.Empty(type.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false));
    }

    [Fact]
    public void NewRegistrationHelpers_CarryNoObsoleteAttribute()
    {
        var addDddBase = typeof(DddConfig).GetMethod(nameof(DddConfig.AddDddBase))!;
        Assert.Empty(addDddBase.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false));

        var addEf = typeof(DddEfServiceCollectionExtensions)
            .GetMethods().First(m => m.Name == "AddDddEntityFramework");
        Assert.Empty(addEf.GetCustomAttributes(typeof(ObsoleteAttribute), inherit: false));
    }
}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
