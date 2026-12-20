using BLL;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Filters;

namespace WebApi;

/// <summary>
/// דוחה בקשה שגדולה ממגבלת הנתיב עוד לפני קריאת הטופס, עם 413 והודעה בעברית.
/// בלי זה קישור המודל בולע את החריגה ומחזיר 400 טכני באנגלית.
/// </summary>
public class SizeLimitFilter : IResourceFilter
{
    public const string TooLarge = "הקובץ גדול מדי";

    public void OnResourceExecuting(ResourceExecutingContext c)
    {
        var limit = c.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize;
        if (limit is { } max && c.HttpContext.Request.ContentLength > max) throw new AppException(TooLarge, 413);
    }

    public void OnResourceExecuted(ResourceExecutedContext c) { }
}
