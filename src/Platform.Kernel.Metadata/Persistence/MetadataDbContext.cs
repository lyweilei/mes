using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Platform.Kernel.Data;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Persistence;

/// <summary>元数据内核的租户上下文，schema <c>kernel</c>（docs/standards/06 §1）。</summary>
internal sealed class MetadataDbContext(DbContextOptions<MetadataDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<FieldDefinition> FieldDefinitions => Set<FieldDefinition>();

    public DbSet<SavedListView> ListViews => Set<SavedListView>();

    public DbSet<FormDefinition> FormDefinitions => Set<FormDefinition>();

    /// <summary>选项与规则以契约 JSON 存入 jsonb（不是导航到其他实体）。</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<ListViewSettings>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<ListViewSettings>, JsonColumnComparer<ListViewSettings>>();
        configurationBuilder.Properties<IReadOnlyList<FieldOption>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<FieldOption>>, JsonColumnComparer<IReadOnlyList<FieldOption>>>();
        configurationBuilder.Properties<IReadOnlyList<ListColumn>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<ListColumn>>, JsonColumnComparer<IReadOnlyList<ListColumn>>>();
        configurationBuilder.Properties<IReadOnlyList<FilterCondition>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<FilterCondition>>, JsonColumnComparer<IReadOnlyList<FilterCondition>>>();
        configurationBuilder.Properties<IReadOnlyList<SortSpec>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<SortSpec>>, JsonColumnComparer<IReadOnlyList<SortSpec>>>();
        configurationBuilder.Properties<IReadOnlyList<FormLayoutGroup>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<FormLayoutGroup>>, JsonColumnComparer<IReadOnlyList<FormLayoutGroup>>>();
        configurationBuilder.Properties<IReadOnlyList<FormLayoutDetail>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<FormLayoutDetail>>, JsonColumnComparer<IReadOnlyList<FormLayoutDetail>>>();
        configurationBuilder.Properties<IReadOnlyList<Guid>>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<IReadOnlyList<Guid>>, JsonColumnComparer<IReadOnlyList<Guid>>>();
        configurationBuilder.Properties<AttachmentOptions>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<AttachmentOptions>, JsonColumnComparer<AttachmentOptions>>();
        configurationBuilder.Properties<FieldRules>()
            .HaveColumnType("jsonb")
            .HaveConversion<JsonColumnConverter<FieldRules>, JsonColumnComparer<FieldRules>>();
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ConfigureFieldDefinition(modelBuilder);
        ConfigureListView(modelBuilder);
        ConfigureFormDefinition(modelBuilder);
    }

    private static void ConfigureFormDefinition(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<FormDefinition>(entity =>
        {
            entity.ToTable("form_definition", table => table.HasCheckConstraint("ck_form_definition_columns", "columns BETWEEN 1 AND 4"));
            entity.HasKey(form => form.Id);
            entity.Property(form => form.Id).ValueGeneratedNever();
            entity.Property(form => form.BusinessObjectCode).IsRequired();
            entity.Property(form => form.Name).IsRequired();

            // 名称在对象内唯一；一个对象至多一套默认表单
            entity.HasIndex(form => new { form.TenantId, form.BusinessObjectCode, form.Name })
                .IsUnique()
                .HasDatabaseName("ux_form_definition_name");
            entity.HasIndex(form => new { form.TenantId, form.BusinessObjectCode })
                .IsUnique()
                .HasFilter("is_default")
                .HasDatabaseName("ux_form_definition_default");
        });

    private static void ConfigureListView(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<SavedListView>(entity =>
        {
            entity.ToTable("list_view", table => table.HasCheckConstraint("ck_list_view_scope", "scope IN ('personal', 'public')"));
            entity.HasKey(view => view.Id);
            entity.Property(view => view.Id).ValueGeneratedNever();
            entity.Property(view => view.BusinessObjectCode).IsRequired();
            entity.Property(view => view.Name).IsRequired();
            entity.Property(view => view.Scope)
                .HasConversion(scope => SavedListView.ScopeToStore(scope), value => SavedListView.ScopeFromStore(value))
                .IsRequired();

            // 视图名称：公共视图在对象内唯一；个人视图在「对象 + 所有者」内唯一
            entity.HasIndex(view => new { view.TenantId, view.BusinessObjectCode, view.Name })
                .IsUnique()
                .HasFilter("scope = 'public'")
                .HasDatabaseName("ux_list_view_public_name");
            entity.HasIndex(view => new { view.TenantId, view.BusinessObjectCode, view.OwnerUserId, view.Name })
                .IsUnique()
                .HasFilter("scope = 'personal'")
                .HasDatabaseName("ux_list_view_personal_name");
        });

    private static void ConfigureFieldDefinition(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<FieldDefinition>(entity =>
        {
            entity.ToTable("field_definition", table =>
            {
                table.HasCheckConstraint(
                    "ck_field_definition_status",
                    $"status IN ('{FieldDefinition.StatusActive}', '{FieldDefinition.StatusDeleted}')");
                table.HasCheckConstraint(
                    "ck_field_definition_type",
                    $"type IN ({string.Join(", ", FieldTypes.AllStoreNames.Select(name => $"'{name}'"))})");
            });

            entity.HasKey(field => field.Id);
            entity.Property(field => field.Id).ValueGeneratedNever();
            entity.Property(field => field.BusinessObjectCode).IsRequired();
            entity.Property(field => field.Code).IsRequired();
            entity.Property(field => field.Name).IsRequired();
            entity.Property(field => field.Status).IsRequired();
            entity.Property(field => field.ReferenceObject);
            entity.Property(field => field.Type)
                .HasConversion(type => FieldTypes.ToStore(type), value => FieldTypes.FromStore(value))
                .IsRequired();
            entity.Ignore(field => field.IsDeleted);
            entity.Ignore(field => field.Key);

            // 编码在对象内唯一，含已删除的字段：删除后编码不复用（ADR 0009）
            entity.HasIndex(field => new { field.TenantId, field.BusinessObjectCode, field.Code })
                .IsUnique()
                .HasDatabaseName("ux_field_definition_tenant_id_business_object_code_code");
        });

    /// <summary>以契约的 JSON 形式（camelCase、省略 null）存入 jsonb。</summary>
    internal sealed class JsonColumnConverter<T>() : ValueConverter<T, string>(
        value => JsonSerializer.Serialize(value, SchemaJson.Options),
        json => JsonSerializer.Deserialize<T>(json, SchemaJson.Options)!) // 列中只会写入非 null 的值
        where T : class;

    /// <summary>按 JSON 内容比较，快照为深拷贝。</summary>
    internal sealed class JsonColumnComparer<T>() : ValueComparer<T>(
        (left, right) => JsonSerializer.Serialize(left, SchemaJson.Options) == JsonSerializer.Serialize(right, SchemaJson.Options),
        value => JsonSerializer.Serialize(value, SchemaJson.Options).GetHashCode(StringComparison.Ordinal),
        value => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SchemaJson.Options), SchemaJson.Options)!) // 同上
        where T : class;
}
