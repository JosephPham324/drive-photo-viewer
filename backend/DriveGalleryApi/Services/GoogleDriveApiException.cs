using System.Net;

namespace DriveGalleryApi.Services;

public class GoogleDriveApiException : Exception
{
    public HttpStatusCode? StatusCode { get; }

    public GoogleDriveApiException(string message, HttpStatusCode? statusCode = null) 
        : base(message)
    {
        StatusCode = statusCode;
    }

    public GoogleDriveApiException(string message, Exception innerException, HttpStatusCode? statusCode = null) 
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}
