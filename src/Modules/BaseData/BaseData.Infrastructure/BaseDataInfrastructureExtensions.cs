using BaseData.Application.Boms;
using BaseData.Application.DefectItems;
using BaseData.Application.Departments;
using BaseData.Application.Equipments;
using BaseData.Application.EquipmentTypes;
using BaseData.Application.Import;
using BaseData.Application.MaterialCategories;
using BaseData.Application.Materials;
using BaseData.Application.Processes;
using BaseData.Application.Routings;
using BaseData.Application.Units;
using BaseData.Application.Users;
using BaseData.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data;
using Platform.Kernel.Lists;
using Platform.Kernel.Permissions;

namespace BaseData.Infrastructure;

/// <summary>基础资料模块的基础设施装配，由 <c>BaseDataModule.RegisterServices</c> 调用。</summary>
public static class BaseDataInfrastructureExtensions
{
    public static IServiceCollection AddBaseDataInfrastructure(this IServiceCollection services)
    {
        services.AddTenantDbContext<BaseDataDbContext>(BaseDataDbContext.SchemaName);
        services.AddScoped<IMaterialRepository, MaterialRepository>();
        services.AddScoped<IDepartmentRepository, DepartmentRepository>();
        services.AddScoped<IDepartmentUserDirectory, DepartmentUserDirectory>();
        services.AddScoped<IMaterialCategoryRepository, MaterialCategoryRepository>();
        services.AddScoped<IMaterialCategoryUsage, MaterialCategoryUsage>();
        services.AddScoped<IUnitRepository, UnitRepository>();
        services.AddScoped<IUnitUsage, UnitUsage>();
        services.AddScoped<IMaterialReferences, MaterialReferences>();
        services.AddScoped<IBomRepository, BomRepository>();
        services.AddScoped<IImportLookup, ImportLookup>();
        services.AddScoped<IRoutingRepository, RoutingRepository>();
        services.AddScoped<IDefectItemRepository, DefectItemRepository>();
        services.AddScoped<IDefectItemReferences, DefectItemReferences>();
        services.AddScoped<IEquipmentTypeRepository, EquipmentTypeRepository>();
        services.AddScoped<IEquipmentTypeReferences, EquipmentTypeReferences>();
        services.AddScoped<IReferenceDisplayResolver, EquipmentTypeDisplayResolver>();
        services.AddScoped<IEquipmentRepository, EquipmentRepository>();
        services.AddScoped<IProcessRepository, ProcessRepository>();
        services.AddScoped<IProcessReferences, ProcessReferences>();
        services.AddScoped<IReferenceDisplayResolver, ProcessDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, UserDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, DefectItemDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, MaterialDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, RoutingDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, DepartmentDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, MaterialCategoryDisplayResolver>();
        services.AddScoped<IReferenceDisplayResolver, UnitDisplayResolver>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOrganizationDirectory, OrganizationDirectory>();
        return services;
    }
}
