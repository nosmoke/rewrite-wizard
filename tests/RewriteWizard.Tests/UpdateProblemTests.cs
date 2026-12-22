using System.Net;
using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class UpdateProblemTests
{
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public void A_refused_update_check_does_not_blame_the_internet_connection(HttpStatusCode code)
    {
        var text = UpdateProblem.Explain(new HttpRequestException("refused", null, code));
        Assert.Contains("too many", text);
        Assert.DoesNotContain("connection", text);
    }

    [Fact]
    public void Another_answer_from_GitHub_names_its_number() =>
        Assert.Contains("error 503", UpdateProblem.Explain(new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable)));

    [Fact]
    public void No_answer_points_to_the_internet_connection()
    {
        Assert.Contains("internet connection", UpdateProblem.Explain(new HttpRequestException("no such host")));
        Assert.Contains("internet connection", UpdateProblem.Explain(new TaskCanceledException()));
    }

    [Fact]
    public void Any_other_problem_is_named() => Assert.Contains("disk is full", UpdateProblem.Explain(new IOException("disk is full")));
}
