namespace Fonbec.Web.Ui.Models.Chapter;

public class ChapterCreateBindModel
{
    public string ChapterName { get; set; } = null!;

    public string SenderEmailLocalPart { get; set; } = string.Empty;

    public string SenderEmailDomain { get; set; } = string.Empty;

    public string ChapterNotes { get; set; } = null!;
}