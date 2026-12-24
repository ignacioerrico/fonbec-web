namespace Fonbec.Web.DataAccess.Constants;

public static class MaxLength
{
    public static class Auditable
    {
        public const int Notes = 128;
    }

    public static class FonbecWebUser
    {
        public const int Email = 128; // Default is 256
        public const int FirstName = 40;
        public const int LastName = 40;
        public const int NickName = 20;
        public const int PhoneNumber = 32;
    }

    public static class Chapter
    {
        public const int Name = 30;
        public const int EmailSubjectPrefix = 50;
    }

    /// <summary>
    /// Values according to the email standards (RFC 5321, RFC 5322, and RFC 1035).
    /// </summary>
    public static class EmailAddress
    {
        public const int LocalPart = 64;
        public const int Domain = 253;
        public const int IndividualDomain = 63;
        public const int CompleteAddress = 254;
    }

    public static class ChapterEmailTemplate
    {
        public const int Subject = 200;
        public const int Body = 4000;
    }

    public static class Company
    {
        public const int Name = 30;
        public const int Email = 128;
        public const int PhoneNumber = 32;
    }

    public static class SendAlsoTo
    {
        public const int Name = FonbecWebUser.FirstName + 1 + FonbecWebUser.LastName;
    }

    public static class PointOfContact
    {
        public const int FirstName = 40;
        public const int LastName = 40;
        public const int NickName = 20;
        public const int Email = 128;
        public const int PhoneNumber = 32;
    }

    public static class Document
    {
        public const int YouTubeVideoId = 20;
        public const int TextContent = 8192;
        public const int UploaderNotes = 512;
        public const int RejectionNotes = 512;
        public const int Description = 256;
    }

    public static class DocumentDescriptionOption
    {
        public const int Text = Document.Description;
    }

    public static class LetterExemption
    {
        public const int Reason = 512;
    }

    public static class BlobPath
    {
        public const int StoragePath = 512;
        public const int MimeType = 128;
    }

    public static class RejectedReason
    {
        public const int Code = 32;
        public const int Description = 256;
    }

    public static class RecipientMessage
    {
        public const int Body = 2000;
    }

    public static class Assessment
    {
        public const int IssuesNotes = 1024;
        public const int Appraisal = 1024;
    }
}