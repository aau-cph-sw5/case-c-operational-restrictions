namespace Backend.Exceptions;

public class UserAlreadyExistsException : Exception
{
    public UserAlreadyExistsException(string email)
        : base($"A user with email {email} already exists")
    {
    }

    public UserAlreadyExistsException(string email, Exception innerException)
        : base($"A user with email {email} already exists", innerException)
    {
    }
}
