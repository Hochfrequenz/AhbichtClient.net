using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AhbichtClient.Model;
using EDILibrary;

namespace AhbichtClient;

/// <summary>
/// a client for the ahbicht-functions REST API
/// </summary>
/// <remarks>
/// The routes of the API are served at the root of the host (e.g. <c>https://ahbicht.hochfrequenz.app/ResolvePackageConditionExpression/...</c>), without an <c>/api</c> prefix.
/// Only scheme, host and port of the <see cref="HttpClient.BaseAddress"/> are used; a path in the base address (e.g. a trailing <c>/</c> or <c>/api</c>) is ignored.
/// </remarks>
public class AhbichtRestClient
    : IPackageKeyToConditionResolver,
        IConditionKeyToTextResolver,
        ICategorizedKeyExtractor,
        IContentEvaluator
{
    private readonly IAhbichtAuthenticator _authenticator;
    private readonly HttpClient _httpClient;

    private readonly JsonSerializerOptions _jsonSerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        // the API expects enum values like "FULFILLED" (upper snake case) and rejects "Fulfilled"
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
    };

    /// <summary>
    /// Provide the constructor with a http client factory.
    /// It will create a client from said factory and use the <paramref name="httpClientName"/> for that.
    /// </summary>
    /// <param name="httpClientFactory">factory to create the http client from</param>
    /// <param name="authenticator">something that tells you whether and how you need to authenticate yourself at ahbichtfunctions</param>
    /// <param name="httpClientName">name used to create the client</param>
    public AhbichtRestClient(
        IHttpClientFactory httpClientFactory,
        IAhbichtAuthenticator authenticator,
        string httpClientName = "AhbichtClient"
    )
    {
        _httpClient = httpClientFactory.CreateClient(httpClientName);
        if (_httpClient.BaseAddress == null)
        {
            throw new ArgumentNullException(
                nameof(httpClientFactory),
                $"The http client factory must provide a base address for the client with name '{httpClientName}'"
            );
        }

        _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
    }

    /// <summary>
    /// Make sure that the client is authenticated, if necessary
    /// </summary>
    private async Task EnsureAuthentication()
    {
        if (_authenticator.UseAuthentication())
        {
            var token = await _authenticator.Authenticate(_httpClient);
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                token
            );
        }
    }

    /// <summary>
    /// tests if ahbicht backend is available
    /// </summary>
    /// <remarks>
    /// Note that this does _not_ check if you're authenticated.
    /// The method will probably throw an <see cref="HttpRequestException"/> if the host cannot be found.
    /// </remarks>
    /// <returns>
    /// Returns true iff the ahbicht backend/ahbicht function is available under the configured base address.
    /// </returns>
    public async Task<bool> IsAvailable()
    {
        // The API has no health route and answers 404 on "/".
        // The OpenAPI document is served without any authentication, e.g. https://ahbicht.hochfrequenz.app/openapi.json
        var uriBuilder = new UriBuilder(_httpClient.BaseAddress!) { Path = "/openapi.json" };
        var response = await _httpClient.GetAsync(uriBuilder.Uri.AbsoluteUri);
        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        var content = await response.Content.ReadAsStringAsync();
        return content.Contains("/ResolvePackageConditionExpression/");
    }

    public async Task<PackageKeyConditionExpressionMapping> ResolvePackage(
        string packageKey,
        EdifactFormat format,
        EdifactFormatVersion formatVersion
    )
    {
        ArgumentNullException.ThrowIfNull(packageKey);

        if (!packageKey.EndsWith("P"))
        {
            throw new ArgumentException($"The package key '{packageKey}' has to end with 'P'");
        }

        var uriBuilder = new UriBuilder(_httpClient!.BaseAddress!)
        {
            Path = $"/ResolvePackageConditionExpression/{formatVersion}/{format}/{packageKey}",
        };

        var convertUrl = uriBuilder.Uri.AbsoluteUri;
        await EnsureAuthentication();
        var httpResponse = await _httpClient.GetAsync(convertUrl);
        var responseContent = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode)
        {
            switch (httpResponse.StatusCode)
            {
                case HttpStatusCode.Unauthorized when !_authenticator.UseAuthentication():
                    throw new AuthenticationException(
                        $"Did you correctly set up the {nameof(IAhbichtAuthenticator)}?"
                    );
                case HttpStatusCode.NotFound:
                    // the API answers 404 with {"detail": "..."} for unknown packages
                    throw new PackageNotResolvableException(
                        packageKey,
                        $"The package key '{packageKey}' could not be found: {responseContent}"
                    );
                default:
                    throw new HttpRequestException(
                        $"Could not map package key '{packageKey}'; Status code: {httpResponse.StatusCode} / {responseContent}"
                    );
            }
        }

        try
        {
            var responseBody = JsonSerializer.Deserialize<PackageKeyConditionExpressionMapping>(
                responseContent!,
                _jsonSerializerOptions
            );
            return responseBody!;
        }
        catch (JsonException jse)
        {
            // the bad thing is: the backend returns a success status code with a error body
            var errorBody = JsonSerializer.Deserialize<ErrorResponse>(
                responseContent!,
                _jsonSerializerOptions
            );
            throw new PackageNotResolvableException(
                packageKey,
                $"The package key '{packageKey}' could not be found: {errorBody!.ErrorMessage} / {jse.Message}"
            );
        }
    }

    public async Task<ConditionKeyConditionTextMapping> ResolveCondition(
        string conditionKey,
        EdifactFormat format,
        EdifactFormatVersion formatVersion
    )
    {
        ArgumentNullException.ThrowIfNull(conditionKey);

        if (conditionKey.Contains("[") || conditionKey.Contains("]"))
        {
            throw new ArgumentException(
                $"The condition key '{conditionKey}' must not contain square brackets"
            );
        }

        var uriBuilder = new UriBuilder(_httpClient!.BaseAddress!)
        {
            Path = $"/ResolveConditionText/{formatVersion}/{format}/{conditionKey}",
        };

        var convertUrl = uriBuilder.Uri.AbsoluteUri;
        await EnsureAuthentication();
        var httpResponse = await _httpClient.GetAsync(convertUrl);
        var responseContent = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode)
        {
            switch (httpResponse.StatusCode)
            {
                case HttpStatusCode.Unauthorized when !_authenticator.UseAuthentication():
                    throw new AuthenticationException(
                        $"Did you correctly set up the {nameof(IAhbichtAuthenticator)}?"
                    );
                case HttpStatusCode.NotFound:
                    // the API answers 404 with {"detail": "..."} for unknown conditions
                    throw new ConditionNotResolvableException(
                        conditionKey,
                        $"The condition key '{conditionKey}' could not be found: {responseContent}"
                    );
                default:
                    throw new HttpRequestException(
                        $"Could not map condition key '{conditionKey}'; Status code: {httpResponse.StatusCode} / {responseContent}"
                    );
            }
        }

        try
        {
            var responseBody = JsonSerializer.Deserialize<ConditionKeyConditionTextMapping>(
                responseContent!,
                _jsonSerializerOptions
            );
            return responseBody!;
        }
        catch (JsonException jse)
        {
            // the bad thing is: the backend returns a success status code with a error body
            var errorBody = JsonSerializer.Deserialize<ErrorResponse>(
                responseContent!,
                _jsonSerializerOptions
            );
            throw new ConditionNotResolvableException(
                conditionKey,
                $"The condition key '{conditionKey}' could not be found: {errorBody!.ErrorMessage} / {jse.Message}"
            );
        }
    }

    public async Task<CategorizedKeyExtract> ExtractKeys(string expression)
    {
        if (expression is null || string.IsNullOrWhiteSpace(expression))
        {
            throw new ArgumentNullException(nameof(expression));
        }

        var uriBuilder = new UriBuilder(_httpClient!.BaseAddress!)
        {
            Path = "/CategorizedKeyExtract/", // trailing slash is part of the route; without it the server answers with a redirect
            Query = $"expression={expression}",
        };

        var requestUri = uriBuilder.Uri.AbsoluteUri;
        await EnsureAuthentication();
        var httpResponse = await _httpClient.GetAsync(requestUri);
        var responseContent = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode)
        {
            switch (httpResponse.StatusCode)
            {
                case HttpStatusCode.Unauthorized when !_authenticator.UseAuthentication():
                    throw new AuthenticationException(
                        $"Did you correctly set up the {nameof(IAhbichtAuthenticator)}?"
                    );
                case HttpStatusCode.UnprocessableEntity:
                    // the API answers 422 with {"detail": "Syntax error ..."} for malformed expressions
                    throw new CategorizedKeyExtractError(
                        expression,
                        $"The expression '{expression}' could not be parsed: {responseContent}"
                    );
                default:
                    throw new HttpRequestException(
                        $"Could not parse expression '{expression}'; Status code: {httpResponse.StatusCode} / {responseContent}"
                    );
            }
        }

        try
        {
            var responseBody = JsonSerializer.Deserialize<CategorizedKeyExtract>(
                responseContent!,
                _jsonSerializerOptions
            );
            return responseBody!;
        }
        catch (JsonException jse)
        {
            // the bad thing is: the backend returns a success status code with a error body
            var errorBody = JsonSerializer.Deserialize<ErrorResponse>(
                responseContent!,
                _jsonSerializerOptions
            );
            throw new CategorizedKeyExtractError(
                expression,
                $"The condition key '{expression}' could not be found: {errorBody!.ErrorMessage} / {jse.Message}"
            );
        }
    }

    public async Task<AhbExpressionEvaluationResult> Evaluate(
        string ahbExpression,
        ContentEvaluationResult contentEvaluationResult
    )
    {
        if (ahbExpression is null || string.IsNullOrWhiteSpace(ahbExpression))
        {
            throw new ArgumentNullException(nameof(ahbExpression));
        }

        if (contentEvaluationResult is null)
        {
            throw new ArgumentNullException(nameof(contentEvaluationResult));
        }

        var uriBuilder = new UriBuilder(_httpClient!.BaseAddress!)
        {
            Path = "/ParseExpression/", // trailing slash is part of the route; without it the server answers with a redirect
            Query = $"expression={ahbExpression}",
        };

        var convertUrl = uriBuilder.Uri.AbsoluteUri;
        await EnsureAuthentication();
        var requestJson = JsonSerializer.Serialize(contentEvaluationResult, _jsonSerializerOptions);
        var httpResponse = await _httpClient.PostAsync(
            convertUrl,
            new StringContent(requestJson, Encoding.UTF8, "application/json")
        );
        var responseContent = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode)
        {
            switch (httpResponse.StatusCode)
            {
                case HttpStatusCode.Unauthorized when !_authenticator.UseAuthentication():
                    throw new AuthenticationException(
                        $"Did you correctly set up the {nameof(IAhbichtAuthenticator)}?"
                    );
                case HttpStatusCode.UnprocessableEntity:
                    // the API answers 422 with {"detail": "..."} for malformed expressions
                    throw new ExpressionNotEvaluatableException(
                        ahbExpression,
                        $"The expression '{ahbExpression}' could not be evaluated: {responseContent}"
                    );
                default:
                    throw new HttpRequestException(
                        $"Could not parse and evaluate expression '{ahbExpression}'; Status code: {httpResponse.StatusCode} / {responseContent}"
                    );
            }
        }

        try
        {
            var responseBody = JsonSerializer.Deserialize<AhbExpressionEvaluationResult>(
                responseContent!,
                _jsonSerializerOptions
            );
            return responseBody!;
        }
        catch (JsonException jse)
        {
            var errorBody = JsonSerializer.Deserialize<ErrorResponse>(
                responseContent!,
                _jsonSerializerOptions
            );
            // todo: be more precise in the exception; Was is malformed? Are data missing?
            throw new ExpressionNotEvaluatableException(
                ahbExpression,
                $"The expression '{ahbExpression}' could not be evaluated: {errorBody!.ErrorMessage} / {jse.Message}"
            );
        }
    }
}
