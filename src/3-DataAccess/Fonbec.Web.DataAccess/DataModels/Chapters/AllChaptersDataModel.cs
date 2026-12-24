using Fonbec.Web.DataAccess.Entities.Abstract;

namespace Fonbec.Web.DataAccess.DataModels.Chapters;

public class AllChaptersDataModel(Auditable auditable) : AuditableDataModel(auditable)
{
    public int ChapterId { get; set; }

    public string SenderEmailAddress { get; set; } = null!;

    public string ChapterName { get; set; } = null!;

    public bool IsChapterActive { get; set; }
}