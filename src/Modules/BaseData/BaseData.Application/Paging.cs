namespace BaseData.Application;

/// <summary>候选项查询的分页参数：页码从 1 起，每页默认 20、至多 100。</summary>
internal static class Paging
{
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize) =>
        (Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? 20, 1, 100));
}
