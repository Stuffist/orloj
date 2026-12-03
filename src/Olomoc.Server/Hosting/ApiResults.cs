using Olomoc.Tournaments;

namespace Olomoc.Server.Hosting;

/// <summary>A refused request's answer: its problems (keys translated by the browser), as JSON.</summary>
public static class ApiResults
{
    public static IResult Problems(IReadOnlyList<Problem> problems, int status) =>
        Results.Json(new ProblemList(problems), statusCode: status);

    /// <summary>A single problem.</summary>
    public static IResult Fail(string key, int status, params string[] args) => Problems([Problem.Of(key, args)], status);
}
