using System.Net;
using System.Net.Sockets;

namespace RewriteWizard.Core;

/// <summary>Says in plain words why looking for or downloading a new version failed.</summary>
public static class UpdateProblem
{
    public static string Explain(Exception error) => error switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            "GitHub is refusing requests from your internet address for now, because there were too many. Try again in an hour.",
        HttpRequestException { StatusCode: { } code } => $"GitHub, where new versions are kept, answered with error {(int)code}. Try again later.",
        HttpRequestException or SocketException or OperationCanceledException or TimeoutException =>
            "GitHub, where new versions are kept, could not be reached. Check your internet connection and try again.",
        _ => $"Something went wrong: {error.Message}",
    };
}
