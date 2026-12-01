using Soffritto.Core;

namespace Soffritto.Presentation;

/// <summary>How a PR's status reads: all approved, changes asked for, or nothing decided yet.</summary>
public enum PullRequestTone
{
    Neutral,
    Approved,
    Changes,
}

/// <param name="Key">Stable identity of the to-do, for notifications: it changes when the to-do becomes a different one.</param>
/// <param name="Count">How many things it stands for (comments to answer), 1 otherwise.</param>
/// <param name="Text">The to-do as the row shows it.</param>
/// <param name="Alert">The to-do as a sentence on its own, with the PR number.</param>
public sealed record PullRequestTodo(string Key, int Count, string Text, string Alert);

/// <param name="Detail">The reviewers with their votes, one per line.</param>
public sealed record PullRequestState(IReadOnlyList<PullRequestTodo> Todos, string Status, PullRequestTone Tone, string Detail);

/// <summary>
/// What a PR asks of the user and how its votes stand: the rule of the PR panel's rows, shared by
/// the app and the MCP server.
/// </summary>
public static class PullRequestTodos
{
    // On the user's own PRs there is work only while they are drafts: the reviewer puts them back
    // into draft when handing the PR back to the author, mirroring other people's PRs, where a
    // draft asks for nothing. While the PR is published, votes and comments stay in the details but
    // are not to-dos. In draft there is something to do when a reviewer asks for changes or a
    // comment awaits a reply (the last word in the thread is not the user's). Threads opened by the
    // user themselves always count: they are reminders to resolve, like other people's comments.
    public static PullRequestState Mine(PullRequestSummary pr, string? myId)
    {
        var people = pr.Reviewers.Where(r => !r.IsGroup).ToList();
        var detail = people.Count == 0
            ? "No reviewers"
            : string.Join(Environment.NewLine, people.Select(r => $"{r.Name}: {VoteName(r.Vote)}{(r.IsRequired ? " (required)" : string.Empty)}"));

        var todos = new List<PullRequestTodo>();
        if (pr.IsDraft)
        {
            foreach (var reviewer in people.Where(r => r.Vote < 0))
            {
                var todo = reviewer.Vote == -10 ? $"rework: rejected by {reviewer.Name}" : $"changes requested by {reviewer.Name}";
                todos.Add(new PullRequestTodo($"vote|{pr.Id}|{reviewer.Id}|{reviewer.Vote}", 1, todo, $"Your PR !{pr.Id}: {todo}."));
            }

            var replies = pr.ActiveThreads.Count(t => !IsMe(t.LastAuthorId, myId) || IsMe(t.AuthorIds[0], myId));
            if (replies > 0)
            {
                var todo = replies == 1 ? "reply to 1 comment" : $"reply to {replies} comments";
                todos.Add(new PullRequestTodo($"replies|{pr.Id}", replies, todo, $"Your PR !{pr.Id}: {todo}."));
            }
        }

        var approved = people.Count(r => r.Vote > 0);
        var (status, tone) = people.Count == 0 ? ("no reviewers", PullRequestTone.Neutral)
            : people.Any(r => r.Vote < 0) ? ("changes requested", PullRequestTone.Changes)
            : approved == people.Count ? ("approved", PullRequestTone.Approved)
            : ($"{approved}/{people.Count} approvals", PullRequestTone.Neutral);

        return new PullRequestState(todos, status, tone, detail);
    }

    // On other people's PRs the to-dos are the vote and the replies to the user's own comments. A
    // draft asks for nothing: when the author publishes it again, the work reappears and becomes a notification.
    public static PullRequestState ToReview(PullRequestSummary pr, string? myId)
    {
        var vote = pr.Reviewers.FirstOrDefault(r => IsMe(r.Id, myId))?.Vote ?? 0;
        var detail = string.Join(Environment.NewLine, pr.Reviewers.Where(r => !r.IsGroup).Select(r => $"{r.Name}: {VoteName(r.Vote)}"));

        var todos = new List<PullRequestTodo>();
        if (vote == 0 && !pr.IsDraft)
        {
            todos.Add(new PullRequestTodo($"review|{pr.Id}", 1, "to review and vote", $"PR !{pr.Id} by {pr.Author}: to review and vote."));
        }

        var replies = pr.IsDraft ? 0 : pr.ActiveThreads.Count(t => t.AuthorIds.Any(a => IsMe(a, myId)) && !IsMe(t.LastAuthorId, myId));
        if (replies > 0)
        {
            var todo = replies == 1 ? "1 reply to your comments" : $"{replies} replies to your comments";
            todos.Add(new PullRequestTodo($"replies|{pr.Id}", replies, todo, $"PR !{pr.Id} by {pr.Author}: {todo}."));
        }

        var status = vote == 0 ? "you have not voted" : $"you voted: {VoteName(vote)}";
        var tone = vote > 0 ? PullRequestTone.Approved : vote < 0 ? PullRequestTone.Changes : PullRequestTone.Neutral;
        return new PullRequestState(todos, status, tone, detail);
    }

    /// <summary>A reviewer's vote in words.</summary>
    public static string VoteName(int vote) => vote switch
    {
        10 => "approved",
        5 => "approved with suggestions",
        -5 => "waiting for author",
        -10 => "rejected",
        _ => "no vote",
    };

    private static bool IsMe(string id, string? myId) => string.Equals(id, myId, StringComparison.OrdinalIgnoreCase);
}
