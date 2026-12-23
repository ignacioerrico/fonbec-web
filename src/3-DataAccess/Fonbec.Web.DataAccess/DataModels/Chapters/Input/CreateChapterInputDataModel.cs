namespace Fonbec.Web.DataAccess.DataModels.Chapters.Input;

public class CreateChapterInputDataModel
{
    public string SenderEmailAddress { get; set; } = null!;
    public int ChapterId { get; set; }

    public string ChapterName { get; set; } = string.Empty;

    public int ChapterCreatedById { get; set; }

    public string? ChapterNotes { get; set; }
}