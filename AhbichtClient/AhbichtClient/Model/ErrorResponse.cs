namespace AhbichtClient.Model;

/// <summary>
/// the former Azure Functions based backend (ahbicht-functions v1.x) returned this object when an error occurred.
/// Instead of e.g. HTTP Status Code 400, an error object was returned with a status code 200.
/// The current backend uses proper status codes (404, 422) and a <c>{"detail": ...}</c> body instead.
/// The status code is only part of the response body in <see cref="Code"/>
/// </summary>
internal class ErrorResponse
{
    /// <summary>
    /// Error message returned by the server / ahbicht backend
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("error")]
    public required string ErrorMessage { get; set; }

    /// <summary>
    /// http status code, e.g 400 for bad request
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("code")]
    public int Code { get; set; }
}
