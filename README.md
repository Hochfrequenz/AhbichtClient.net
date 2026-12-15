[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Nuget Package](https://badgen.net/nuget/v/AhbichtClient)

# AhbichtClient.NET
A client to use features of the Python library [AHBicht](https://github.com/Hochfrequenz/ahbicht) in the .NET universe.
For this library to work you need a backend, that exposes AHBicht features via a REST API.
This backend is available on the public internet, free of charge but without warranty by Hochfrequenz at `https://ahbicht.hochfrequenz.app` (a container; the former Azure Functions host `ahbicht.azurewebsites.net` is gone).
But you can host it yourself like any other microservice.
Hochfrequenz can provide you with a standalone Docker image; Contact [@JoschaMetze](https://github.com/joschametze) (`joscha.metze+ahbicht@hochfrequenz.de`).

## Installation

Install it from nuget [AhbichtClient](https://www.nuget.org/packages/AhbichtClient):

```bash
dotnet add package AhbichtClient
```

## How to use this library (Quickstart with public backend)

https://github.com/Hochfrequenz/AhbichtClient.net/blob/b234147488d95ac773d4f3942b5b1125dd4004ba/AhbichtClient/AhbichtClientQuickStartApp/Program.cs#L1-L54

This prints:
> The package '10P' is equivalent to [20] ∧ [244]
> 
> where '[244]' refers to 'Wenn SG10 CCI+6++ZA9 (Aggreg. verantw. ÜNB) in dieser SG8 vorhanden'
> 
> To evaluate the expression 'Muss ([1] O [2])[951]' you need to provide values for the following keys: 1, 2 and 951
> 
> The expression 'Muss ([1] O [2])[951]' is evaluated to: True

## How to use this library (Detailed)

### Prerequisites / Account
First of all, you need access to either a local instance of the backend aka [ahbicht-functions](https://github.com/Hochfrequenz/ahbicht-functions) (private repo, private docker image) or use our public API.

#### Local Instance
If you have access to our docker image, check out the [docker-compose.yml](AhbichtClient/AhbichtClient.IntegrationTest/docker-compose.yml) from the integration tests to pull and start the image.

#### Public Instance
If you're just playing around, you can use our public instance at `https://ahbicht.hochfrequenz.app` (stage: `https://ahbicht-stage.hochfrequenz.app`).
We can't guarantee uptime or performance, but it should be good enough for testing.

### Upgrading from 0.2.x
- The public API moved from `ahbicht.azurewebsites.net` (gone) to `https://ahbicht.hochfrequenz.app`; adapt your base address. The routes have no `/api` prefix any more (a base address that still contains `/api` keeps working, see below).
- The client needs a v2.x backend; old v1 Azure Functions backends are no longer supported.
- Enums are sent in upper case on the wire (`FULFILLED`, not `Fulfilled`); this only matters if you talk to the backend yourself.
- The backend now reports errors as HTTP 404 (unknown package/condition) and 422 (malformed expression, but also invalid request parameters such as an unknown format version) with a JSON body `{"detail": ...}` instead of a 200 with an error body. The client maps those to the same exceptions as before (`PackageNotResolvableException`, `ConditionNotResolvableException`, `CategorizedKeyExtractError`, `ExpressionNotEvaluatableException`). A 404 or 422 without a `detail` body (wrong host, proxy, redeploying container) is not an answer of the API and surfaces as `HttpRequestException`.
- `IsAvailable()` requests `/openapi.json`; it returns false if that route is disabled in your deployment.

### Authentication

You need to provide something that implements `IAhbichtAuthenticator` to the `AhbichtClient`.
Theoretically there are two ways to authenticate, but in practice there is no authentication as of today.

#### No Authentication

If you're hosting ahbicht-function in the same network or your localhost or our public API, there is no authentication, you can use the `NoAuthenticator`.

```csharp
using AhbichtClient;
var myAuthenticator = new NoAuthenticator();
```
Its name says it all 😉 - but you still need it.

#### OAuth2 Client and Secret
If, in the future, Hochfrequenz provided you with a client Id and secret, you can use the `ClientIdClientSecretAuthenticator` class like this:

```csharp
using AhbichtClient;
var myAuthenticator = new ClientIdClientSecretAuthenticator("YOUR_CLIENT_ID", "YOUR_CLIENT_SECRET");
```

#### Base Address
The `HttpClient` instance used by the `AhbichtRestClient` class has to have a `BaseAddress` set.
Use e.g. `https://ahbicht.hochfrequenz.app` for our demo system.
The API serves its routes at the root of the host (e.g. `https://ahbicht.hochfrequenz.app/ResolvePackageConditionExpression/FV2404/UTILMD/10P`), **without** an `/api` prefix (that was the case for the former Azure Functions host).
The client only uses scheme, host and port of the base address; a path in the base address, such as a trailing `/` or `/api`, is ignored.
So `https://ahbicht.hochfrequenz.app`, `https://ahbicht.hochfrequenz.app/` and `https://ahbicht.hochfrequenz.app/api` all work.
Note that the backend must be the current (v2.x) ahbicht-functions; v1.x (Azure Functions, routes below `/api`) is not supported any more.

### Use with ASP.NET Core
This library is thought to be  primarily used in ASP.NET Core applications.
That's why it assumes that you have an `IHttpClientFactory` available in your dependency injection container.
See the [`ExampleAspNetCoreApplication/Program.cs`](AhbichtClient/ExampleAspNetCoreApplication/Program.cs) for a minimal working example.

### Use without ASP.NET Core
If you're not using ASP.NET Core, you can still use this library but setting up th `IHttpClientFactory` comes with a bit of boilerplate.
See the [`MweWithoutAspNetTest.cs`](AhbichtClient/AhbichtClient.IntegrationTest/MweWithoutAspNetTest.cs) for a minimal working example.

### Modular by Design
All the features from above are available in the `AhbichtRestClient` class but abstracted into small distinct interfaces:

https://github.com/Hochfrequenz/AhbichtClient.net/blob/b30b2aeb53ed98f03a1a69f7d7c2de8d6489a5c1/AhbichtClient/AhbichtClient/AhbichtRestClient.cs#L15

This allows you to freely integrate AHBicht with your own software.
You could for example implement parts of the logic AHBicht provides on your own (e.g. package/condition resolution).
Also for unit testing and mocking, these interfaces are very useful.

## Development

### Integration Tests

The integration tests start the image `ghcr.io/hochfrequenz/ahbicht-functions:v2.10.2` (a FastAPI app listening on port 80 in the container, mapped to `localhost:7071`; see [docker-compose.yml](AhbichtClient/AhbichtClient.IntegrationTest/docker-compose.yml)).
To run them locally, log in to the GitHub Container Registry to access the `ghcr.io/hochfrequenz/ahbicht-functions` image.
You need read access to that package and a token with the `read:packages` scope, e.g. a [classic personal access token](https://github.com/settings/tokens) or the GitHub CLI token (`gh auth refresh -s read:packages` once):

```bash
gh auth token | docker login ghcr.io -u YOUR_GITHUB_USERNAME --password-stdin
```

(The CI pipeline uses the workflow's `GITHUB_TOKEN` instead; no personal token is needed there.)

### Release (CI/CD)

To release a new version of this library, [create a new release](https://github.com/Hochfrequenz/AhbichtClient.net/releases/new) in GitHub.
Make sure its tag starts with `v` and the version number, e.g. `v1.2.3`.
Tags without a release won't trigger the release workflow; This enforces that you have to write a changelog before releasing.
Releases are not restricted to the main branch, but we prefer them to happen there.

## Related Tools and Context
This repository is part of the [Hochfrequenz Libraries and Tools for a truly digitized market communication](https://github.com/Hochfrequenz/digital_market_communication/).

## License
This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.

## Hochfrequenz
[Hochfrequenz Unternehmensberatung GmbH](https://www.hochfrequenz.de) is a Grünwald (near Munich) based consulting company with offices in Berlin, Leipzig, Cologne and Bremen and attractive remote options.
We're not only a main contributor for open source software for German utilities but, according to [Kununu ratings](https://www.kununu.com/de/hochfrequenz-unternehmensberatung1), also among the most attractive employers within the German energy market. Applications of talented developers are welcome at any time!
Please consider visiting our [career page](https://www.hochfrequenz.de/index.php/karriere/aktuelle-stellenausschreibungen/full-stack-entwickler) (German only).
