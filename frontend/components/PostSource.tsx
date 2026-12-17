type Source = { feedName?: string | null; sourceId?: string | null; postTitle: string };

export function PostSource({ post }: { post: Source }) {
  const match = post.sourceId?.match(/^at:\/\/(did:[a-z]+:[a-zA-Z0-9._:%-]+)\/app\.bsky\.feed\.post\/([a-zA-Z0-9._~-]+)$/);
  return (
    <div className="thread-title">
      {post.feedName && <span>{post.feedName} • </span>}
      {match ? (
        <a href={`https://bsky.app/profile/${match[1]}/post/${match[2]}`}
           rel="noopener noreferrer" target="_blank">
          View on Bluesky ↗
        </a>
      ) : post.postTitle}
    </div>
  );
}
