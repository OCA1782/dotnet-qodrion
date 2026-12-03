namespace Qodrion.Api.Auth;

public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string ApproverOnly = "ApproverOnly";
    public const string AdminOrApprover = "AdminOrApprover";
    public const string AdminOrReviewer = "AdminOrReviewer";
    public const string AdminOrReviewerOrApprover = "AdminOrReviewerOrApprover";
}
