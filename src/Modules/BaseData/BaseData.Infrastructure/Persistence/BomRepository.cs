using BaseData.Application.Boms;
using BaseData.Application.Materials;
using BaseData.Domain.Boms;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class BomRepository(BaseDataDbContext db) : IBomRepository
{
    // 递归查询都在调用方的事务里执行（RLS 租户变量已设置），表不带租户条件。
    // 展开：子项沿各自「生效」的 BOM 继续；visited 记录沿途的物料，数据里即便有环也不会死循环；sort_path 保证先序。
    private const string ExpandSql = """
        WITH RECURSIVE tree AS (
            SELECT b.id AS bom_id, l.line_no, l.child_material_id AS material_id, l.qty, l.loss_rate, l.is_key_part,
                   1 AS level, ARRAY[l.line_no] AS sort_path, l.line_no::text AS key, NULL::text AS parent_key,
                   ARRAY[b.parent_material_id, l.child_material_id] AS visited,
                   least(round(@quantity * l.qty * (1 + l.loss_rate / 100), 9), @limit::numeric) AS cumulative
            FROM basedata.bom b
            JOIN basedata.bom_line l ON l.bom_id = b.id
            WHERE b.id = @bomId
            UNION ALL
            SELECT cb.id, cl.line_no, cl.child_material_id, cl.qty, cl.loss_rate, cl.is_key_part,
                   t.level + 1, t.sort_path || cl.line_no, t.key || '.' || cl.line_no::text, t.key,
                   t.visited || cl.child_material_id,
                   least(round(t.cumulative * cl.qty * (1 + cl.loss_rate / 100), 9), @limit::numeric)
            FROM tree t
            JOIN basedata.bom cb ON cb.parent_material_id = t.material_id AND cb.status = 'active'
            JOIN basedata.bom_line cl ON cl.bom_id = cb.id
            WHERE t.level < @levels AND NOT (cl.child_material_id = ANY (t.visited))
        )
        SELECT t.key AS key, t.parent_key AS parentkey, t.level AS level, t.bom_id AS bomid, t.line_no AS lineno,
               t.material_id AS materialid, t.qty AS qty, t.loss_rate AS lossrate, t.is_key_part AS iskeypart,
               t.cumulative AS cumulativeqty,
               EXISTS (SELECT 1 FROM basedata.bom x WHERE x.parent_material_id = t.material_id AND x.status = 'active') AS haschildren,
               (t.level >= @levels AND EXISTS (SELECT 1 FROM basedata.bom x WHERE x.parent_material_id = t.material_id AND x.status = 'active')) AS truncated
        FROM tree t
        ORDER BY t.sort_path
        """;

    // 反查：第一层是直接使用该物料的 BOM（可按状态筛选），再向上只沿生效 BOM 找使用了这些父项的 BOM。
    private const string WhereUsedCte = """
        WITH RECURSIVE used AS (
            SELECT 1 AS level, b.id AS bom_id, l.line_no, l.qty, l.loss_rate, l.is_key_part, b.parent_material_id AS up_material,
                   ARRAY[@materialId, b.parent_material_id] AS visited
            FROM basedata.bom_line l
            JOIN basedata.bom b ON b.id = l.bom_id
            WHERE l.child_material_id = @materialId AND (@status::text IS NULL OR b.status = @status::text)
            UNION ALL
            SELECT u.level + 1, b.id, l.line_no, l.qty, l.loss_rate, l.is_key_part, b.parent_material_id,
                   u.visited || b.parent_material_id
            FROM used u
            JOIN basedata.bom_line l ON l.child_material_id = u.up_material
            JOIN basedata.bom b ON b.id = l.bom_id AND b.status = 'active'
            WHERE u.level < @levels AND NOT (b.parent_material_id = ANY (u.visited))
        )
        """;

    private const string WhereUsedPageSql = WhereUsedCte + """

        SELECT u.level AS level, u.bom_id AS bomid, b.code AS bomcode, b.version_no AS versionno, b.status AS status,
               b.parent_material_id AS parentmaterialid, m.code AS parentmaterialcode, m.name AS parentmaterialname,
               u.line_no AS lineno, u.qty AS qty, u.loss_rate AS lossrate, u.is_key_part AS iskeypart
        FROM used u
        JOIN basedata.bom b ON b.id = u.bom_id
        JOIN basedata.material m ON m.id = b.parent_material_id
        ORDER BY u.level, m.code, b.version_no, u.line_no
        LIMIT @limit OFFSET @offset
        """;

    private const string WhereUsedCountSql = WhereUsedCte + "\nSELECT count(*) FROM used";

    // 循环检测用：从种子物料出发，沿生效 BOM 可达的全部「父项 → 子项」边。UNION（去重）保证有环也会终止。
    private const string ActiveStructureSql = """
        WITH RECURSIVE reach AS (
            SELECT s AS material_id FROM unnest(@seeds) AS s
            UNION
            SELECT l.child_material_id
            FROM reach r
            JOIN basedata.bom b ON b.parent_material_id = r.material_id AND b.status = 'active'
            JOIN basedata.bom_line l ON l.bom_id = b.id
        )
        SELECT DISTINCT b.parent_material_id AS parentid, l.child_material_id AS childid
        FROM basedata.bom b
        JOIN basedata.bom_line l ON l.bom_id = b.id
        WHERE b.status = 'active' AND b.parent_material_id IN (SELECT material_id FROM reach)
        """;

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, commitWhen, cancellationToken);

    public Task<Bom?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Boms.Include(bom => bom.Lines).SingleOrDefaultAsync(bom => bom.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Boms.AnyAsync(bom => bom.Code == code, cancellationToken);

    public Task<bool> VersionExistsAsync(Guid parentMaterialId, string versionNo, Guid? exceptBomId, CancellationToken cancellationToken) =>
        db.Boms.AnyAsync(bom => bom.ParentMaterialId == parentMaterialId && bom.VersionNo == versionNo && bom.Id != exceptBomId, cancellationToken);

    public async Task<IReadOnlyList<string>> GetVersionNosAsync(Guid parentMaterialId, CancellationToken cancellationToken) =>
        await db.Boms.AsNoTracking().Where(bom => bom.ParentMaterialId == parentMaterialId).Select(bom => bom.VersionNo).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Material>> FindMaterialsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Materials.AsNoTracking().Where(material => ids.Contains(material.Id)).ToDictionaryAsync(material => material.Id, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Unit>> FindUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Units.AsNoTracking().Where(unit => ids.Contains(unit.Id)).ToDictionaryAsync(unit => unit.Id, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetActiveStructureAsync(IReadOnlyCollection<Guid> seedMaterialIds, CancellationToken cancellationToken)
    {
        if (seedMaterialIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<Guid>>();
        }

        var edges = await QueryAsync<Edge>(ActiveStructureSql, new { seeds = seedMaterialIds.ToArray() }, cancellationToken).ConfigureAwait(false);
        return edges.GroupBy(edge => edge.ParentId).ToDictionary(group => group.Key, group => (IReadOnlyList<Guid>)[.. group.Select(edge => edge.ChildId)]);
    }

    public async Task<IReadOnlyList<Bom>> FindActiveByParentAsync(Guid parentMaterialId, Guid exceptBomId, CancellationToken cancellationToken) =>
        await db.Boms.Where(bom => bom.ParentMaterialId == parentMaterialId && bom.Status == BomStatuses.Active && bom.Id != exceptBomId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<BomExpandRow>> ExpandAsync(Guid bomId, int levels, decimal quantity, CancellationToken cancellationToken) =>
        [.. await QueryAsync<BomExpandRow>(ExpandSql, new { bomId, levels, quantity, limit = BomLine.CumulativeLimit }, cancellationToken).ConfigureAwait(false)];

    public async Task LockStructureAsync(Guid tenantId, CancellationToken cancellationToken) =>
        _ = await QueryAsync<int>("SELECT 1 FROM (SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))) AS locked", new { key = "basedata.bom_structure:" + tenantId.ToString("N") }, cancellationToken).ConfigureAwait(false);

    public async Task<(IReadOnlyList<BomWhereUsedRow> Rows, long Total)> WhereUsedAsync(
        Guid materialId, int levels, string? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var parameters = new { materialId, levels, status, limit = pageSize, offset = (page - 1) * pageSize };
        var total = (await QueryAsync<long>(WhereUsedCountSql, parameters, cancellationToken).ConfigureAwait(false)).Single();
        var rows = await QueryAsync<BomWhereUsedRow>(WhereUsedPageSql, parameters, cancellationToken).ConfigureAwait(false);
        return ([.. rows], total);
    }

    public void Add(Bom bom) => db.Boms.Add(bom);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Bom bom) => db.Boms.Remove(bom);

    public void AddLine(BomLine line) => db.BomLines.Add(line);

    public void RemoveLine(BomLine line) => db.BomLines.Remove(line);

    public void ExpectVersion(Bom bom, long version) => db.ExpectVersion(bom, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BaseDataDbContext.BomCodeIndex })
        {
            throw new BomCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BaseDataDbContext.BomVersionIndex })
        {
            throw new BomVersionDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BaseDataDbContext.BomActiveIndex })
        {
            throw new BomActiveConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.BomParentMaterialForeignKey or BaseDataDbContext.BomLineChildMaterialForeignKey,
        })
        {
            throw new BomRelationViolatedException(exception);
        }
    }

    /// <summary>在当前事务的连接上执行手写查询（RLS 租户变量已由事务拦截器设置）。</summary>
    private async Task<IEnumerable<T>> QueryAsync<T>(string sql, object parameters, CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("BOM 查询必须在事务内执行（RLS）。");
        return await db.Database.GetDbConnection().QueryAsync<T>(new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed record Edge(Guid ParentId, Guid ChildId);
}

/// <summary>物料被 BOM（作父项或子项）或工艺路线（作适用物料）引用：引用后不能改计量单位、不能删除（F-B03、ADR 0032 #7）。</summary>
internal sealed class MaterialReferences(BaseDataDbContext db) : IMaterialReferences
{
    public async Task<bool> IsReferencedAsync(Guid materialId, CancellationToken cancellationToken) =>
        await db.Boms.AnyAsync(bom => bom.ParentMaterialId == materialId, cancellationToken).ConfigureAwait(false)
        || await db.BomLines.AnyAsync(line => line.ChildMaterialId == materialId, cancellationToken).ConfigureAwait(false)
        || await db.RoutingMaterials.AnyAsync(row => row.MaterialId == materialId, cancellationToken).ConfigureAwait(false);
}
