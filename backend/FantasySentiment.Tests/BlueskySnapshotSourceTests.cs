using System.Net;
using System.Net.Http.Json;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Providers;
using FantasySentiment.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Tests;

public sealed class BlueskySnapshotSourceTests
{
    private const string Feed = "at://did:plc:publisher/app.bsky.feed.generator/football";
    private const string Prefix = "at://did:plc:postauthor/app.bsky.feed.post/";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-15T06:00:00Z");
    private static readonly NflSlate Slate = new(new NflWeek(2026, 2, 14),
        [new GameWindow(Now.AddHours(-5), Now)], 120);

    [Fact]
    public async Task CountsOnlyIndividualPostsAndRepliesInGameWindows()
    {
        var game = Slate.Games.Single();
        var pregame = Post("root", "Before", replies: 2, at: game.Kickoff.AddSeconds(-1));
        var kickoff = Post("kick", "During", "root", "root", at: game.Kickoff.ToOffset(TimeSpan.FromHours(-5)));
        var last = Post("last", "After", "root", "kick", at: game.Through);
        var late = Post("late", "Too late", "root", "last", at: game.Through.AddSeconds(1));
        var source = Source(Settings(), uri => uri.AbsolutePath.EndsWith("getFeed")
            ? Json(new { feed = new[] { new { post = pregame } } })
            : Json(new { thread = new { post = pregame, replies = new[]
                { new { post = kickoff }, new { post = last }, new { post = late } } } }));

        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Equal("bluesky-nfl-2026-2-14", data.Key);
        Assert.Equal(14, data.Week);
        Assert.Contains("Dec 14", data.Name);
        var comments = Assert.Single(data.Posts).Comments;
        Assert.Equal(["During", "After"], comments.Select(c => c.Body));
        Assert.Null(comments[0].ParentSourceId);
        Assert.Equal(Prefix + "kick", comments[1].ParentSourceId);
    }

    [Fact]
    public async Task KeepsOlderGameDaysRechecksSavedTimesAndPrefersFreshLikes()
    {
        var thursday = new GameWindow(Now.AddHours(-101), Now.AddHours(-96));
        var slate = Slate with { Games = [thursday, .. Slate.Games] };
        SampledPost Saved(string id, DateTimeOffset at) => new(Prefix + id, "Fantasy",
            new SnapshotSourceComment(Prefix + id, null, at, 1, "Saved"));
        var source = Source(Settings(), _ => Json(new { feed = new[]
        {
            new { post = Post("monday", "Current", likes: 8) },
            new { post = Post("saturday", "Off day", ageHours: 48) }
        } }));

        var data = await source.LoadAsync(slate,
            [Saved("thursday", thursday.Through), Saved("late", thursday.Through.AddSeconds(1)),
             Saved("monday", Now.AddHours(-1))], CancellationToken.None);
        Assert.Contains("Dec 10, Dec 14", data.Name);
        Assert.DoesNotContain("partial", data.Name);
        var comments = data.Posts.SelectMany(t => t.Comments).ToDictionary(c => c.SourceId);
        Assert.Equal(2, comments.Count);
        Assert.Equal(1, comments[Prefix + "thursday"].LikeCount);
        Assert.Equal(8, comments[Prefix + "monday"].LikeCount);
    }

    [Fact]
    public async Task MarksMissingGameDatesAndChecksEmbeddedParentsIndependently()
    {
        var slate = Slate with { Games = [new GameWindow(Now.AddHours(-101), Now.AddHours(-96)), .. Slate.Games] };
        var root = Post("monday", "Eligible");
        var source = Source(Settings(), _ => Json(new { feed = new[]
        {
            new { post = Post("late", "Late", "monday", "monday", ageHours: -1), reply = new { root } }
        } }));
        var data = await source.LoadAsync(slate, [], CancellationToken.None);
        Assert.Equal("Eligible", Assert.Single(Assert.Single(data.Posts).Comments).Body);
        Assert.Contains("partial", data.Name);
        Assert.DoesNotContain("Dec 10", data.Name);
    }

    [Fact]
    public async Task DropsLinksInTextFacetsCardsSavedDataAndNestedRepliesWithoutLosingCleanChildren()
    {
        var card = new Dictionary<string, string> { ["$type"] = "app.bsky.embed.external" };
        var link = new Dictionary<string, string> { ["$type"] = "app.bsky.richtext.facet#link" };
        var root = Post("root", "Details https://example.org/a", replies: 2);
        var source = Source(Settings(), uri => uri.AbsolutePath.EndsWith("getFeed")
            ? Json(new { feed = new object[]
            {
                new { post = root },
                new { post = Post("bare", "Look at news.example.com/a") },
                new { post = Post("www", "www.example.org") },
                new { post = new { uri = Prefix + "facet", record = new { text = "Read more", createdAt = Now,
                    facets = new[] { new { features = new[] { link } } } } } },
                new { post = new { uri = Prefix + "card", record = new { text = "Story", createdAt = Now, embed = card } } },
                new { post = new { uri = Prefix + "quote", record = new { text = "Story", createdAt = Now,
                    embed = new { media = card } } } }
            } })
            : Json(new { thread = new { post = root, replies = new[]
            {
                new { post = Post("link", "Watch HTTP://example.test/", "root", "root") },
                new { post = Post("clean", "Tucker Kraft is awesome! 13.5 points #NFL", "root", "root") }
            } } }));
        var data = await source.LoadAsync(Slate, [
            new SampledPost(Prefix + "saved", "Fantasy", new(Prefix + "saved", null, Now, 1, "go to t.co/123")),
            new SampledPost(Prefix + "facet", "Fantasy", new(Prefix + "facet", null, Now, 1, "Read more"))
        ], default);
        var comment = Assert.Single(Assert.Single(data.Posts).Comments);
        Assert.Equal(Prefix + "clean", comment.SourceId);
        Assert.Null(comment.ParentSourceId);
    }

    [Fact]
    public async Task LegacyPostsRequireLinkVerificationBeforeReuse()
    {
        var source = Source(Settings(), uri =>
        {
            if (uri.AbsolutePath.EndsWith("getFeed")) return Json(new { feed = Array.Empty<object>() });
            Assert.EndsWith("getPosts", uri.AbsolutePath);
            return Json(new { posts = new[] { Post("ok", "Still here"), Post("old", "https://not-eligible.com") } });
        });
        SampledPost Previous(string id) => new(Prefix + id, "Fantasy", new(Prefix + id, null, Now, 0, "Was saved"), true);
        var data = await source.LoadAsync(Slate, [Previous("ok"), Previous("old")], default);
        Assert.Equal("Still here", Assert.Single(Assert.Single(data.Posts).Comments).Body);
    }

    [Fact]
    public async Task FollowsOpaqueCursorsAndDeduplicatesAcrossPagesFeedsAndReposts()
    {
        var options = Settings();
        options.Feeds.Add("Second", Feed + "2");
        options.MaxPagesPerFeed = 4;
        var requests = new List<string>();
        var original = Post("a", "CMC is elite.", likes: 7);
        var source = Source(options, uri =>
        {
            requests.Add(uri.Query);
            Assert.EndsWith("app.bsky.feed.getFeed", uri.AbsolutePath);
            Assert.Contains("limit=25", uri.Query);
            return Json(new
            {
                cursor = "a+b&x=y",
                feed = new object[] { new { post = original }, new { post = original, reason = new { by = "repost" } } }
            });
        });

        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Equal(4, requests.Count);
        Assert.Contains("&cursor=a%2Bb%26x%3Dy", requests[1]);
        Assert.DoesNotContain("cursor", requests[2]);
        var thread = Assert.Single(data.Posts);
        var comment = Assert.Single(thread.Comments);
        Assert.Equal(Prefix + "a", comment.SourceId);
        Assert.Equal("CMC is elite.", comment.Body);
        Assert.Equal(7, comment.LikeCount);
        Assert.Null(comment.ParentSourceId);
    }

    [Fact]
    public async Task PreservesNestedRepliesAndIncludesRootExactlyOnce()
    {
        var root = Post("root", "Pitts is washed.", replies: 1);
        var reply = Post("reply", "Nah he will be fine.", "root", "root");
        var child = Post("child", "Agreed.", "root", "reply");
        var calls = 0;
        var source = Source(Settings(), uri =>
        {
            if (uri.AbsolutePath.EndsWith("getFeed"))
            {
                return Json(new { feed = new[] { new { post = reply }, new { post = root } } });
            }

            calls++;
            Assert.Contains("getPostThread", uri.AbsolutePath);
            Assert.Contains(Uri.EscapeDataString(Prefix + "root"), uri.Query);
            Assert.Contains("depth=3", uri.Query);
            return Json(new
            {
                thread = new
                {
                    post = root,
                    replies = new object[]
                    {
                        new { post = reply, replies = new[] { new { post = child } } },
                        new { blocked = true },
                        new { notFound = true }
                    }
                }
            });
        });

        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Equal(1, calls);
        var thread = Assert.Single(data.Posts);
        var comments = thread.Comments.ToDictionary(c => c.SourceId);
        Assert.Equal(3, comments.Count);
        Assert.Equal(Prefix + "root", comments[Prefix + "reply"].ParentSourceId);
        Assert.Equal(Prefix + "reply", comments[Prefix + "child"].ParentSourceId);
    }

    [Fact]
    public async Task UsesEmbeddedParentWithinWindowAndSkipsUnavailableOrOldText()
    {
        var options = Settings();
        options.MaxThreads = 0;
        var old = Post("root", "Outside window", ageHours: 96);
        var parent = Post("parent", "Puka is great.", "root", "root");
        var reply = Post("reply", "Yeah.", "root", "parent");
        var source = Source(options, _ => Json(new
        {
            feed = new object[]
            {
                new { post = reply, reply = new { root = old, parent } },
                new { post = Post("blank", "  ") },
                new { post = Post("future", "Wrong clock", ageHours: -10) },
                new { post = Post("orphan", "Unknown.", "root", "missing") },
                new { post = new { blocked = true } }
            }
        }));

        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        var comments = Assert.Single(data.Posts).Comments.ToDictionary(c => c.SourceId);
        Assert.Equal(3, comments.Count);
        Assert.Equal(Prefix + "parent", comments[Prefix + "reply"].ParentSourceId);
        Assert.Null(comments[Prefix + "parent"].ParentSourceId);
        Assert.Null(comments[Prefix + "orphan"].ParentSourceId);
    }

    [Fact]
    public async Task KeepsOtherFeedsWhenOneIsUnavailableAndMarksPartialResults()
    {
        var options = Settings();
        options.Feeds.Add("Second", Feed + "2");
        var calls = 0;
        var source = Source(options, _ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json(new { feed = new[] { new { post = Post("root", "Purdy was great.") } } }));
        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Single(data.Posts);
        Assert.Contains("partial", data.Name);
    }

    [Fact]
    public async Task RateLimitStopsFurtherRequests()
    {
        var options = Settings();
        options.Feeds.Add("Second", Feed + "2");
        var calls = 0;
        var source = Source(options, _ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        });
        var error = await Assert.ThrowsAsync<BlueskyCollectionException>(() => source.LoadAsync(Slate, [], CancellationToken.None));
        Assert.Contains("rate limit", error.Message);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task EmptyCollectionCannotReplaceExistingSnapshot()
    {
        var source = Source(Settings(), _ => Json(new { feed = Array.Empty<object>() }));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => source.LoadAsync(Slate, [], CancellationToken.None));
    }

    [Fact]
    public async Task HonorsPageAndThreadLimits()
    {
        var options = Settings();
        options.MaxThreads = 1;
        var calls = 0;
        var source = Source(options, uri =>
        {
            calls++;
            return uri.AbsolutePath.EndsWith("getFeed")
                ? Json(new { cursor = "more", feed = new[]
                    {
                        new { post = Post("r1", "CMC", replies: 2) },
                        new { post = Post("r2", "Pitts", replies: 2) }
                    } })
                : Json(new { thread = new { post = Post("r1", "CMC") } });
        });
        var data = await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Equal(2, calls);
        Assert.Equal(2, data.Posts.Count);
    }

    [Fact]
    public async Task ReplyBudgetReachesMoreThanTheFirstFeed()
    {
        var options = Settings();
        options.MaxThreads = 2;
        options.Feeds.Add("Second", Feed + "2");
        var expanded = new List<string>();
        var source = Source(options, uri =>
        {
            var query = Uri.UnescapeDataString(uri.Query);
            if (uri.AbsolutePath.EndsWith("getFeed"))
            {
                var prefix = query.Contains(Feed + "2") ? "b" : "a";
                return Json(new { feed = new[]
                {
                    new { post = Post(prefix + "1", "Puka", replies: 1) },
                    new { post = Post(prefix + "2", "Pitts", replies: 2) }
                } });
            }

            var id = query.Split(Prefix)[1].Split('&')[0];
            expanded.Add(id);
            return Json(new { thread = new { post = Post(id, "Puka") } });
        });

        await source.LoadAsync(Slate, [], CancellationToken.None);
        Assert.Equal(["a1", "b1"], expanded);
    }

    private static object Post(string key, string text, string? root = null, string? parent = null,
        int likes = 0, int replies = 0, int ageHours = 1, DateTimeOffset? at = null) => new
    {
        uri = Prefix + key,
        likeCount = likes,
        replyCount = replies,
        record = new
        {
            text,
            createdAt = at ?? Now.AddHours(-ageHours),
            reply = root is null ? null : new { root = new { uri = Prefix + root }, parent = new { uri = Prefix + parent } }
        }
    };

    private static BlueskyOptions Settings() => new() { PageSize = 25, MaxPagesPerFeed = 1, Feeds = { ["Fantasy"] = Feed } };

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private static BlueskySnapshotSource Source(BlueskyOptions options, Func<Uri, HttpResponseMessage> send) =>
        new(new HttpClient(new Handler(send)) { BaseAddress = new Uri("https://public.api.bsky.app/xrpc/") },
            Options.Create(options), NullLogger<BlueskySnapshotSource>.Instance);

    private sealed class Handler(Func<Uri, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(send(request.RequestUri!));
        }
    }
}
