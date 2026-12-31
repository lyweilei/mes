namespace Platform.Kernel.Printing;

/// <summary>打印模板里「上传」图片的附件归属：设计器上传的图片都登记在这个对象下，渲染时只认这个对象的附件，防止用别的单据附件 ID 越权读图。</summary>
public static class PrintImageAttachment
{
    /// <summary>附件对象代码（由基础资料模块登记到附件目录）。</summary>
    public const string ObjectCode = "basedata.print_template";
}
