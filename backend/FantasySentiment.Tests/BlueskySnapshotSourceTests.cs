using System.Net;
using System.Net.Http.Json;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Tests;

public sealed class BlueskySnapshotSourceTests
{
    private const string Feed = "at://did:plc:publisher/app.bsky.feed.generator/football";
    private const string Prefix = "at://did:plc:postauthor/app.bsky.feed.post/";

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

        var data = await source.LoadAsync(CancellationToken.None);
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

        var data = await source.LoadAsync(CancellationToken.None);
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

        var data = await source.LoadAsync(CancellationToken.None);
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
        var data = await source.LoadAsync(CancellationToken.None);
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
        var error = await Assert.ThrowsAsync<BlueskyCollectionException>(() => source.LoadAsync(CancellationToken.None));
        Assert.Contains("rate limit", error.Message);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task EmptyCollectionCannotReplaceExistingSnapshot()
    {
        var source = Source(Settings(), _ => Json(new { feed = Array.Empty<object>() }));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => source.LoadAsync(CancellationToken.None));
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
        var data = await source.LoadAsync(CancellationToken.None);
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

        await source.LoadAsync(CancellationToken.None);
        Assert.Equal(["a1", "b1"], expanded);
    }

    private static object Post(string key, string text, string? root = null, string? parent = null,
        int likes = 0, int replies = 0, int ageHours = 1) => new
    {
        uri = Prefix + key,
        likeCount = likes,
        replyCount = replies,
        record = new
        {
            text,
            createdAt = DateTimeOffset.UtcNow.AddHours(-ageHours),
            reply = root is null ? null : new { root = new { uri = Prefix + root }, parent = new { uri = Prefix + parent } }
        }
    };

    private static BlueskyOptions Settings() => new() { Feeds = { ["Fantasy"] = Feed } };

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
