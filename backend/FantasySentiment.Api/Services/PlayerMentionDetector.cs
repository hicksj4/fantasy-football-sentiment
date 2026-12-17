using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using FantasySentiment.Api.Domain;

namespace FantasySentiment.Api.Services;

public sealed class PlayerMentionDetector
{
    private static readonly Regex LastNameRegex = new(@"\b(?<last>[A-Za-z][A-Za-z'.-]+)$", RegexOptions.Compiled);
    private static readonly HashSet<string> AmbiguousSingleWordAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "brown",
        "johnson",
        "jones",
        "moore",
        "smith",
        "thomas",
        "williams",
        "wilson"
    };

    private static readonly HashSet<string> RiskySingleWordAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "love"
    };

    private static readonly Regex RiskyAliasFollowingContextRegex = new(
        @"^(?:is|was|looks?|looked|has|had|will|should|can|could|needs?|throws?|throwing|played|playing|started|starting|cooked|bad|good|great|awful|solid|washed|stinks|ok(?:ay)?)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static bool IsLikelySurname(string text, Match span)
    {
        // A full-name span has already won over this token. Accept a lone surname
        // only with player language and never inside a probability construction.
        if (!char.IsUpper(span.Value[0])) return false;
        var before = text[..span.Index].TrimEnd();
        var after = text[(span.Index + span.Length)..].TrimStart();
        const RegexOptions flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (Regex.IsMatch(before, @"\b(?:more|most|less|least|very|highly|quite|probably|will|would|could|seems?|is|was|are|were)$", flags)
            || Regex.IsMatch(after, @"^(?:that|to|because|going|out|in)\b", flags)) return false;
        return RiskyAliasFollowingContextRegex.IsMatch(after)
            || Regex.IsMatch(after, @"^(?:caught|catches|scored|scores|dropped|targets?|td|touchdown|injured|hauled|went|got|['’]s)\b", flags)
            || Regex.IsMatch(before, @"\b(?:start|sit|bench|drop|add|trade|for|to|from|targeting|te)$", flags);
    }

    private static readonly Regex Word = new("[A-Za-z0-9]+", RegexOptions.Compiled);
    private static readonly Regex NextName = new(@"^\s+[A-Z][a-z]{2,}\b");
    private static readonly Regex PreviousName = new(@"\b[A-Z][a-z]{2,}\s+$");
    private static readonly HashSet<string> NonNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "for", "and", "but", "why", "how", "what", "with", "was", "did", "his", "when",
        "start", "sit", "drop", "add", "sell", "buy", "bench", "play", "should", "will", "can",
        "has", "got", "just", "need", "please", "from", "that", "this", "today", "tonight",
        "great", "bad", "good", "awesome", "looks", "out", "touchdown", "yesterday", "against"
    };

    // The processor passes a stable roster for the whole snapshot. Index it once,
    // and visit only aliases starting with a word actually present in the comment.
    private readonly ConditionalWeakTable<IEnumerable<Player>, Dictionary<string, List<AliasGroup>>> _indices = new();

    public IReadOnlyList<PlayerMentionMatch> DetectMentions(string text, IEnumerable<Player> players) =>
        Scan(text, players, null).Matches;

    public MentionScan Scan(string text, IEnumerable<Player> players, IReadOnlySet<string>? gameTeams,
        IReadOnlyDictionary<string, string>? teamNames = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return new([], []);
        var index = _indices.GetValue(players, BuildIndex);
        var hits = new List<(AliasGroup Group, Match Span)>();
        foreach (Match token in Word.Matches(text))
        {
            if (!index.TryGetValue(token.Value, out var groups)) continue;
            foreach (var group in groups)
            {
                var match = group.Pattern.Match(text, token.Index);
                if (match.Success && match.Index == token.Index) hits.Add((group, match));
            }
        }

        var matches = new List<PlayerMentionMatch>();
        var uncertain = new HashSet<string>();
        var occupied = new List<Match>();
        foreach (var (group, span) in hits.OrderByDescending(h => h.Span.Length))
        {
            // Reserve full spans even on repeated names. "Tucker Kraft" must never
            // also generate a Tre Tucker target just because the first token matches.
            if (occupied.Any(m => span.Index < m.Index + m.Length && m.Index < span.Index + span.Length)) continue;
            occupied.Add(span);
            var alias = group.Alias;
            if (alias.Equals("Likely", StringComparison.OrdinalIgnoreCase) && !IsLikelySurname(text, span)) continue;
            if (IsRiskySingleWordAlias(alias) && !HasRiskyAliasEvidence(text, span)) continue;

            var candidates = group.Players;
            var single = !alias.Contains(' ');
            var method = TargetAttributionMethods.Explicit;
            var confidence = single && gameTeams != null ? 0.90 : 1.0;
            Player? player = candidates.Length == 1 ? candidates[0] : null;
            if (single && gameTeams != null && LooksLikePartOfAnotherName(text, span, candidates, teamNames))
            {
                uncertain.Add("unrecognized full name near " + span.Value);
                continue;
            }
            if (IsUnsafeSingleWordAlias(alias)) player = null;
            if (player is null && gameTeams != null && single && char.IsUpper(span.Value[0]))
            {
                var teamMatches = candidates.Where(p => p.Team.Length >= 2 &&
                    (Regex.IsMatch(text, $@"\b{Regex.Escape(p.Team)}\b")
                    || teamNames?.TryGetValue(p.Team, out var name) == true
                    && Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase))).ToArray();
                if (teamMatches.Length == 1)
                {
                    player = teamMatches[0];
                    method = TargetAttributionMethods.TeamContext;
                    confidence = 0.85;
                }
                else if (teamMatches.Length == 0 && candidates.Length == 2 && !IsUnsafeSingleWordAlias(alias)
                    && candidates.All(p => p.Name.EndsWith(" " + alias, StringComparison.OrdinalIgnoreCase)))
                {
                    var playing = candidates.Where(p => gameTeams.Contains(p.Team)).ToArray();
                    if (playing.Length == 1)
                    {
                        player = playing[0];
                        method = TargetAttributionMethods.GameWindow;
                        confidence = 0.70;
                    }
                }
            }
            if (player is null)
            {
                foreach (var candidate in candidates) uncertain.Add(candidate.Name);
                continue;
            }
            var hit = new PlayerMentionMatch(player.Id, player.Name, player.Team, player.Position,
                alias, span.Index, span.Length, method, confidence);
            matches.Add(hit);
        }

        return new(matches.OrderByDescending(m => m.Confidence).DistinctBy(m => m.PlayerId)
            .OrderBy(m => m.StartIndex).ToList(), uncertain.ToArray());
    }

    private static bool LooksLikePartOfAnotherName(string text, Match span, Player[] candidates,
        IReadOnlyDictionary<string, string>? teamNames)
    {
        if (!char.IsUpper(span.Value[0])) return false;
        var previous = PreviousName.Match(text[..span.Index]).Value.Trim();
        var next = NextName.Match(text[(span.Index + span.Length)..]).Value.Trim();
        return candidates.Any(p => p.Name.StartsWith(span.Value + " ", StringComparison.OrdinalIgnoreCase))
                   && next.Length > 0 && !NonNames.Contains(next)
            || candidates.Any(p => p.Name.EndsWith(" " + span.Value, StringComparison.OrdinalIgnoreCase))
                   && previous.Length > 0 && !NonNames.Contains(previous)
                   && teamNames?.Values.Contains(previous, StringComparer.OrdinalIgnoreCase) != true;
    }

    private static Dictionary<string, List<AliasGroup>> BuildIndex(IEnumerable<Player> players)
    {
        var candidates = new List<AliasCandidate>();
        var roster = players.ToList();
        var initials = roster.SelectMany(p => p.Aliases).Select(a => a.Alias)
            .Where(a => !a.Contains(' ')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var player in roster)
        {
            AddCandidate(candidates, player, player.Name);

            var first = player.Name.Split(' ')[0];
            if (initials.Contains(first)) AddCandidate(candidates, player, first);
            var lastNameMatch = LastNameRegex.Match(player.Name);
            if (lastNameMatch.Success)
            {
                AddCandidate(candidates, player, lastNameMatch.Groups["last"].Value);
            }

            foreach (var alias in player.Aliases)
            {
                AddCandidate(candidates, player, alias.Alias);
            }
        }

        return candidates.GroupBy(c => c.Alias, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Any(c => c.Alias.Contains(' ') || c.Player.ExternalId?.StartsWith("sleeper:") != true))
            .Select(g => new AliasGroup(g.Key, g.Select(c => c.Player).DistinctBy(p => p.Id).ToArray(),
                new Regex(BuildAliasPattern(g.Key), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            .GroupBy(group => Word.Match(group.Alias).Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    private static void AddCandidate(List<AliasCandidate> candidates, Player player, string alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        candidates.Add(new AliasCandidate(player, alias.Trim()));
    }

    private static string BuildAliasPattern(string alias)
    {
        var escaped = Regex.Escape(alias.Trim());
        escaped = Regex.Replace(escaped, @"\\\s+", @"\s+");
        return $@"(?<![A-Za-z0-9]){escaped}(?![A-Za-z0-9])";
    }

    private static bool IsUnsafeSingleWordAlias(string alias)
    {
        var normalized = NormalizeAlias(alias);
        return !normalized.Contains(' ') && AmbiguousSingleWordAliases.Contains(normalized);
    }

    private static bool IsRiskySingleWordAlias(string alias)
    {
        var normalized = NormalizeAlias(alias);
        return !normalized.Contains(' ') && RiskySingleWordAliases.Contains(normalized);
    }

    private static bool HasRiskyAliasEvidence(string text, Match match)
    {
        if (match.Value.Length == 0 || !char.IsUpper(match.Value[0]))
        {
            return false;
        }

        var followingText = text[(match.Index + match.Length)..].TrimStart();
        return RiskyAliasFollowingContextRegex.IsMatch(followingText);
    }

    public static string NormalizeAlias(string value)
    {
        var normalized = Regex.Replace(value.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();
        return Regex.Replace(normalized, @"\s+", " ");
    }

    private sealed record AliasCandidate(Player Player, string Alias);
    private sealed record AliasGroup(string Alias, Player[] Players, Regex Pattern);
}

public sealed record MentionScan(IReadOnlyList<PlayerMentionMatch> Matches, IReadOnlyList<string> Uncertain);

public sealed record PlayerMentionMatch(
    int PlayerId,
    string PlayerName,
    string Team,
    string Position,
    string MatchedAlias,
    int StartIndex,
    int Length,
    string Method = TargetAttributionMethods.Explicit,
    double Confidence = 1.0);
