namespace api.Constants;

// the error messages this API writes itself, kept in one place so they are easy to find and translate later
public static class ErrorMessages
{
    public const string InvalidCredentials = "Invalid username or password.";
    public const string LockedOut = "Too many failed attempts. Try again in a few minutes.";
    public const string LoginRequired = "Please log in.";
    public const string RefreshTokenRotated = "The refresh token was just replaced by another request. Retry with the new one.";

    public const string TeamNotFound = "Team not found.";
    public const string DuplicateTeamName = "You already have a team with this name.";

    public const string GroupNotFound = "Group not found.";
    public const string GroupsNotFound = "One or more groups were not found.";
    public const string DuplicateGroupName = "You already have a group with this name.";
    public const string TeamAlreadyInGroup = "This team is already in the group.";
    public const string TeamNotInGroup = "This team is not in the group.";
}
