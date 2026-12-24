using System.Globalization;
using System.Text;
using AICompass.Api.Contracts;

namespace AICompass.Api.Services.Matching;

/// <summary>
/// Deterministic, database-driven AI tool matcher that normalizes user queries,
/// scores published tool metadata without repetition inflation, and generates
/// human-readable explanations grounded in matched database fields.
/// </summary>
public sealed class ToolMatcherService : IToolMatcherService
{
    private const int MaxResults = 3;
    private const int MinimumQualificationScore = 6;

    private const int UseCaseExactWeight = 14;
    private const int UseCaseStemWeight = 10;
    private const int UseCaseIntentWeight = 7;
    private const int UseCaseDescriptionWeight = 6;

    private const int ShortDescriptionPhraseWeight = 10;
    private const int ShortDescriptionExactWeight = 6;
    private const int ShortDescriptionStemWeight = 4;

    private const int DescriptionPhraseWeight = 7;
    private const int DescriptionExactWeight = 4;
    private const int DescriptionStemWeight = 2;

    private const int CategoryNameExactWeight = 8;
    private const int CategoryNameStemWeight = 5;
    private const int CategoryIntentWeight = 4;
    private const int CategoryDescriptionWeight = 6;

    private const int NameExactWeight = 7;
    private const int NameStemWeight = 4;

    private const int MultiAspectCoverageBonus = 5;

    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "app", "apps", "are", "at", "be", "best", "but", "by",
        "can", "could", "do", "does", "find", "for", "from", "get", "goal", "goals",
        "good", "great", "has", "have", "help", "i", "in", "interest", "interests",
        "into", "is", "it", "its", "looking", "make", "me", "my", "need", "of",
        "on", "or", "our", "platform", "please", "problem", "problems", "right",
        "should", "software", "solve", "someone", "something", "task", "tasks",
        "that", "the", "these", "this", "those", "to", "tool", "tools", "use",
        "used", "using", "want", "was", "we", "with", "work", "working", "would",
        "you", "your", "ai",
    };

    // Generic task-to-domain concepts (never tool names) aligned with seeded UseCases/Categories.
    private static readonly Dictionary<string, string[]> IntentDomainMap = new(StringComparer.Ordinal)
    {
        ["email"] = ["writing", "content-creation", "productivity"],
        ["letter"] = ["writing", "content-creation"],
        ["essay"] = ["writing", "content-creation"],
        ["blog"] = ["writing", "content-creation"],
        ["article"] = ["writing", "content-creation", "research"],
        ["copy"] = ["writing", "content-creation"],
        ["copywrite"] = ["writing", "content-creation"],
        ["proofread"] = ["writing"],
        ["grammar"] = ["writing"],
        ["rewrite"] = ["writing"],
        ["draft"] = ["writing", "content-creation"],
        ["summar"] = ["research", "writing", "productivity"],
        ["digest"] = ["research", "productivity"],
        ["condens"] = ["research", "writing"],
        ["pdf"] = ["research", "productivity"],
        ["paper"] = ["research", "learning"],
        ["document"] = ["writing", "research", "productivity"],
        ["note"] = ["productivity", "writing"],
        ["meeting"] = ["productivity"],
        ["calendar"] = ["productivity", "automation"],
        ["schedule"] = ["productivity", "automation"],
        ["organ"] = ["productivity"],
        ["code"] = ["coding"],
        ["program"] = ["coding"],
        ["develop"] = ["coding"],
        ["debug"] = ["coding"],
        ["refactor"] = ["coding"],
        ["script"] = ["coding", "automation"],
        ["api"] = ["coding", "automation"],
        ["sql"] = ["coding", "data-analysis"],
        ["design"] = ["design"],
        ["ui"] = ["design"],
        ["ux"] = ["design"],
        ["mockup"] = ["design"],
        ["wireframe"] = ["design"],
        ["graphic"] = ["design", "content-creation"],
        ["image"] = ["design", "content-creation"],
        ["logo"] = ["design"],
        ["visual"] = ["design", "data-analysis"],
        ["automat"] = ["automation"],
        ["workflow"] = ["automation", "productivity"],
        ["integrat"] = ["automation"],
        ["pipeline"] = ["automation", "data-analysis"],
        ["data"] = ["data-analysis"],
        ["analy"] = ["data-analysis", "research"],
        ["chart"] = ["data-analysis"],
        ["graph"] = ["data-analysis"],
        ["spreadsheet"] = ["data-analysis", "productivity"],
        ["csv"] = ["data-analysis"],
        ["excel"] = ["data-analysis"],
        ["dashboard"] = ["data-analysis"],
        ["insight"] = ["data-analysis", "research"],
        ["research"] = ["research"],
        ["cite"] = ["research"],
        ["citation"] = ["research"],
        ["search"] = ["research"],
        ["learn"] = ["learning"],
        ["study"] = ["learning"],
        ["tutor"] = ["learning"],
        ["quiz"] = ["learning"],
        ["flashcard"] = ["learning"],
        ["course"] = ["learning"],
    };

    private static readonly Dictionary<string, string> StemOverrides = new(StringComparer.Ordinal)
    {
        ["writing"] = "write",
        ["writes"] = "write",
        ["written"] = "write",
        ["wrote"] = "write",
        ["summarize"] = "summar",
        ["summarizes"] = "summar",
        ["summarized"] = "summar",
        ["summarizing"] = "summar",
        ["summarization"] = "summar",
        ["summary"] = "summar",
        ["summaries"] = "summar",
        ["coding"] = "code",
        ["codes"] = "code",
        ["coded"] = "code",
        ["coder"] = "code",
        ["coders"] = "code",
        ["analyze"] = "analy",
        ["analyzes"] = "analy",
        ["analyzed"] = "analy",
        ["analyzing"] = "analy",
        ["analysis"] = "analy",
        ["analytics"] = "analy",
        ["analytical"] = "analy",
        ["automate"] = "automat",
        ["automates"] = "automat",
        ["automated"] = "automat",
        ["automating"] = "automat",
        ["automation"] = "automat",
        ["create"] = "creat",
        ["creates"] = "creat",
        ["created"] = "creat",
        ["creating"] = "creat",
        ["creation"] = "creat",
        ["creative"] = "creat",
        ["integrate"] = "integrat",
        ["integrates"] = "integrat",
        ["integrated"] = "integrat",
        ["integrating"] = "integrat",
        ["integration"] = "integrat",
        ["integrations"] = "integrat",
        ["organize"] = "organ",
        ["organizes"] = "organ",
        ["organized"] = "organ",
        ["organizing"] = "organ",
        ["organization"] = "organ",
        ["productive"] = "productiv",
        ["productivity"] = "productiv",
        ["develop"] = "develop",
        ["developer"] = "develop",
        ["developers"] = "develop",
        ["developing"] = "develop",
        ["development"] = "develop",
        ["programming"] = "program",
        ["programmer"] = "program",
        ["programmers"] = "program",
        ["debugging"] = "debug",
        ["debugged"] = "debug",
        ["debugger"] = "debug",
        ["refactoring"] = "refactor",
        ["refactored"] = "refactor",
        ["condense"] = "condens",
        ["condenses"] = "condens",
        ["condensed"] = "condens",
        ["condensing"] = "condens",
        ["copywriting"] = "copywrite",
        ["copywriter"] = "copywrite",
        ["emails"] = "email",
        ["emailing"] = "email",
        ["emailed"] = "email",
        ["documents"] = "document",
        ["documenting"] = "document",
        ["documented"] = "document",
        ["documentation"] = "document",
        ["studies"] = "study",
        ["studying"] = "study",
        ["studied"] = "study",
    };

    public ToolMatchResponse Match(string query, IReadOnlyList<ToolMatchCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var trimmedQuery = query?.Trim() ?? string.Empty;
        if (trimmedQuery.Length == 0 || candidates.Count == 0)
        {
            return new ToolMatchResponse(trimmedQuery, []);
        }

        var parsedQuery = ParseQuery(trimmedQuery);
        if (parsedQuery.Terms.Count == 0)
        {
            return new ToolMatchResponse(trimmedQuery, []);
        }

        var scored = new List<ScoredCandidate>();
        foreach (var candidate in candidates)
        {
            var evaluation = EvaluateCandidate(parsedQuery, candidate);
            if (evaluation is not null)
            {
                scored.Add(evaluation);
            }
        }

        var topMatches = scored
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.MatchedDistinctTerms.Count)
            .ThenByDescending(entry => entry.MatchedUseCases.Count)
            .ThenByDescending(entry => entry.HasPrimaryTextMatch)
            .ThenByDescending(entry => entry.Candidate.PublishedAt ?? entry.Candidate.CreatedAt)
            .ThenBy(entry => entry.Candidate.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Candidate.Id)
            .Take(MaxResults)
            .Select(entry => new MatchedAiToolDto(
                entry.Candidate.Id,
                entry.Candidate.Name,
                entry.Candidate.Slug,
                entry.Candidate.ShortDescription,
                entry.Candidate.OfficialUrl,
                entry.Candidate.LogoUrl,
                entry.Candidate.Category,
                entry.MatchedUseCases,
                entry.MatchReasons))
            .ToList();

        return new ToolMatchResponse(trimmedQuery, topMatches);
    }

    private static ScoredCandidate? EvaluateCandidate(ParsedQuery query, ToolMatchCandidate candidate)
    {
        var score = 0;
        var matchedQueryTerms = new HashSet<string>(StringComparer.Ordinal);
        var matchedUseCases = new List<string>();
        var matchedDescriptionTerms = new List<string>();
        var matchedDescriptionSeen = new HashSet<string>(StringComparer.Ordinal);
        var matchedNameTerms = new List<string>();
        var matchedNameSeen = new HashSet<string>(StringComparer.Ordinal);
        var categoryMatched = false;
        var hasDirectEvidence = false;
        var hasPrimaryTextMatch = false;

        // 1. Score ToolUseCases (highest structured signal when present).
        foreach (var useCase in candidate.UseCases)
        {
            var nameText = NormalizeText(useCase.Name);
            var slugText = NormalizeText(useCase.Slug);
            var nameTokens = TokenizeMeaningful(nameText);
            var slugTokens = TokenizeMeaningful(slugText);
            var descTokens = TokenizeMeaningful(NormalizeText(useCase.Description));

            var useCaseScore = 0;

            foreach (var term in query.Terms)
            {
                if (nameTokens.Terms.Contains(term.Term) || slugTokens.Terms.Contains(term.Term))
                {
                    useCaseScore = Math.Max(useCaseScore, UseCaseExactWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
                else if (nameTokens.Stems.Contains(term.Stem) || slugTokens.Stems.Contains(term.Stem))
                {
                    useCaseScore = Math.Max(useCaseScore, UseCaseStemWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
                else if (descTokens.Terms.Contains(term.Term) || descTokens.Stems.Contains(term.Stem))
                {
                    useCaseScore = Math.Max(useCaseScore, UseCaseDescriptionWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
            }

            if (useCaseScore == 0 && query.IntentDomainSlugs.Contains(useCase.Slug.ToLowerInvariant()))
            {
                useCaseScore = UseCaseIntentWeight;
            }

            if (useCaseScore > 0)
            {
                score += useCaseScore;
                if (!matchedUseCases.Contains(useCase.Name, StringComparer.OrdinalIgnoreCase))
                {
                    matchedUseCases.Add(useCase.Name);
                }
            }
        }

        // 2. Score ShortDescription (primary advertised capabilities/features).
        var shortDescNormalized = NormalizeText(candidate.ShortDescription);
        var shortDescTokens = TokenizeMeaningful(shortDescNormalized);
        var shortDescScore = ScoreTextField(
            query,
            shortDescNormalized,
            shortDescTokens,
            ShortDescriptionPhraseWeight,
            ShortDescriptionExactWeight,
            ShortDescriptionStemWeight,
            matchedQueryTerms,
            matchedDescriptionTerms,
            matchedDescriptionSeen);

        if (shortDescScore > 0)
        {
            score += shortDescScore;
            hasDirectEvidence = true;
            hasPrimaryTextMatch = true;
        }

        // 3. Score Description (extended features & workflows).
        var descNormalized = NormalizeText(candidate.Description);
        if (descNormalized.Length > 0)
        {
            var descTokens = TokenizeMeaningful(descNormalized);
            var descScore = ScoreTextField(
                query,
                descNormalized,
                descTokens,
                DescriptionPhraseWeight,
                DescriptionExactWeight,
                DescriptionStemWeight,
                matchedQueryTerms,
                matchedDescriptionTerms,
                matchedDescriptionSeen);

            if (descScore > 0)
            {
                score += descScore;
                hasDirectEvidence = true;
            }
        }

        // 4. Score Active Category (inactive categories are already null in projection).
        if (candidate.Category is not null)
        {
            var catNameNormalized = NormalizeText(candidate.Category.Name);
            var catSlugNormalized = NormalizeText(candidate.Category.Slug);
            var catNameTokens = TokenizeMeaningful(catNameNormalized);
            var catSlugTokens = TokenizeMeaningful(catSlugNormalized);
            var catDescTokens = TokenizeMeaningful(NormalizeText(candidate.Category.Description));

            var catScore = 0;
            foreach (var term in query.Terms)
            {
                if (catNameTokens.Terms.Contains(term.Term) || catSlugTokens.Terms.Contains(term.Term))
                {
                    catScore = Math.Max(catScore, CategoryNameExactWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
                else if (catNameTokens.Stems.Contains(term.Stem) || catSlugTokens.Stems.Contains(term.Stem))
                {
                    catScore = Math.Max(catScore, CategoryNameStemWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
                else if (catDescTokens.Terms.Contains(term.Term) || catDescTokens.Stems.Contains(term.Stem))
                {
                    catScore = Math.Max(catScore, CategoryDescriptionWeight);
                    matchedQueryTerms.Add(term.Stem);
                    hasDirectEvidence = true;
                }
            }

            if (catScore == 0 && query.IntentDomainSlugs.Any(domain =>
                    catSlugNormalized.Contains(domain.Replace('-', ' '), StringComparison.Ordinal) ||
                    catNameTokens.Stems.Contains(NormalizeStem(domain.Replace('-', ' ')))))
            {
                catScore = CategoryIntentWeight;
            }

            if (catScore > 0)
            {
                score += catScore;
                categoryMatched = true;
            }
        }

        // 5. Score Tool Name and Slug.
        var nameNormalized = NormalizeText(candidate.Name);
        var slugNormalized = NormalizeText(candidate.Slug);
        var toolNameTokens = TokenizeMeaningful($"{nameNormalized} {slugNormalized}");

        foreach (var term in query.Terms)
        {
            if (toolNameTokens.Terms.Contains(term.Term))
            {
                score += NameExactWeight;
                matchedQueryTerms.Add(term.Stem);
                hasDirectEvidence = true;
                hasPrimaryTextMatch = true;
                if (matchedNameSeen.Add(term.Term))
                {
                    matchedNameTerms.Add(term.Term);
                }
            }
            else if (toolNameTokens.Stems.Contains(term.Stem))
            {
                score += NameStemWeight;
                matchedQueryTerms.Add(term.Stem);
                hasDirectEvidence = true;
                hasPrimaryTextMatch = true;
                if (matchedNameSeen.Add(term.Term))
                {
                    matchedNameTerms.Add(term.Term);
                }
            }
        }

        // 6. Multi-aspect coverage bonus (rewards tools addressing multiple distinct user needs).
        if (matchedQueryTerms.Count > 1)
        {
            score += (matchedQueryTerms.Count - 1) * MultiAspectCoverageBonus;
        }

        if (!hasDirectEvidence || score < MinimumQualificationScore)
        {
            return null;
        }

        var reasons = BuildMatchReasons(
            matchedUseCases,
            categoryMatched ? candidate.Category?.Name : null,
            matchedDescriptionTerms,
            matchedNameTerms);

        if (reasons.Count == 0)
        {
            return null;
        }

        return new ScoredCandidate(
            candidate,
            score,
            matchedQueryTerms,
            matchedUseCases,
            reasons,
            hasPrimaryTextMatch);
    }

    private static int ScoreTextField(
        ParsedQuery query,
        string normalizedText,
        TokenSet fieldTokens,
        int phraseWeight,
        int exactWeight,
        int stemWeight,
        HashSet<string> matchedQueryTerms,
        List<string> matchedDisplayTerms,
        HashSet<string> matchedDisplaySeen)
    {
        var fieldScore = 0;

        foreach (var phrase in query.Phrases)
        {
            if (ContainsWholePhrase(normalizedText, phrase))
            {
                fieldScore += phraseWeight;
            }
        }

        foreach (var term in query.Terms)
        {
            if (fieldTokens.Terms.Contains(term.Term))
            {
                fieldScore += exactWeight;
                matchedQueryTerms.Add(term.Stem);
                if (matchedDisplaySeen.Add(term.Term))
                {
                    matchedDisplayTerms.Add(term.Term);
                }
            }
            else if (fieldTokens.Stems.Contains(term.Stem))
            {
                fieldScore += stemWeight;
                matchedQueryTerms.Add(term.Stem);
                if (matchedDisplaySeen.Add(term.Term))
                {
                    matchedDisplayTerms.Add(term.Term);
                }
            }
        }

        return fieldScore;
    }

    private static IReadOnlyList<string> BuildMatchReasons(
        IReadOnlyList<string> matchedUseCases,
        string? matchedCategoryName,
        IReadOnlyList<string> matchedDescriptionTerms,
        IReadOnlyList<string> matchedNameTerms)
    {
        var reasons = new List<string>(3);

        if (matchedUseCases.Count == 1)
        {
            reasons.Add($"Matches use case: {matchedUseCases[0]}");
        }
        else if (matchedUseCases.Count > 1)
        {
            reasons.Add($"Matches use cases: {string.Join(", ", matchedUseCases.Take(3))}");
        }

        if (!string.IsNullOrWhiteSpace(matchedCategoryName))
        {
            reasons.Add($"Category: {matchedCategoryName}");
        }

        if (matchedDescriptionTerms.Count > 0 && reasons.Count < 3)
        {
            reasons.Add($"Description highlights: {string.Join(", ", matchedDescriptionTerms.Take(4))}");
        }

        if (matchedNameTerms.Count > 0 && reasons.Count < 3)
        {
            reasons.Add($"Tool name matches: {string.Join(", ", matchedNameTerms.Take(3))}");
        }

        return reasons;
    }

    private static ParsedQuery ParseQuery(string input)
    {
        var normalized = NormalizeText(input);
        var rawTokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var meaningfulTerms = new List<QueryTerm>();
        var seenStems = new HashSet<string>(StringComparer.Ordinal);
        var intentDomains = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in rawTokens)
        {
            if (raw.Length < 2 || Stopwords.Contains(raw))
            {
                continue;
            }

            var stem = NormalizeStem(raw);
            if (seenStems.Add(stem))
            {
                meaningfulTerms.Add(new QueryTerm(raw, stem));
            }

            if (IntentDomainMap.TryGetValue(raw, out var mappedFromRaw))
            {
                foreach (var domain in mappedFromRaw) intentDomains.Add(domain);
            }
            if (IntentDomainMap.TryGetValue(stem, out var mappedFromStem))
            {
                foreach (var domain in mappedFromStem) intentDomains.Add(domain);
            }
        }

        var phrases = new List<string>();
        var seenPhrases = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < meaningfulTerms.Count - 1; i++)
        {
            var phrase = $"{meaningfulTerms[i].Term} {meaningfulTerms[i + 1].Term}";
            if (seenPhrases.Add(phrase))
            {
                phrases.Add(phrase);
            }
        }

        return new ParsedQuery(meaningfulTerms, phrases, intentDomains);
    }

    private static TokenSet TokenizeMeaningful(string normalizedText)
    {
        if (string.IsNullOrWhiteSpace(normalizedText))
        {
            return TokenSet.Empty;
        }

        var terms = new HashSet<string>(StringComparer.Ordinal);
        var stems = new HashSet<string>(StringComparer.Ordinal);

        foreach (var token in normalizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length < 2 || Stopwords.Contains(token))
            {
                continue;
            }

            terms.Add(token);
            stems.Add(NormalizeStem(token));
        }

        return new TokenSet(terms, stems);
    }

    internal static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var previousWasSpace = true;

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
                previousWasSpace = false;
            }
            else if (!previousWasSpace)
            {
                builder.Append(' ');
                previousWasSpace = true;
            }
        }

        if (builder.Length > 0 && builder[^1] == ' ')
        {
            builder.Length--;
        }

        return builder.ToString();
    }

    internal static string NormalizeStem(string token)
    {
        if (StemOverrides.TryGetValue(token, out var mapped))
        {
            return mapped;
        }

        if (token.Length > 5 && token.EndsWith("ies", StringComparison.Ordinal))
        {
            return token[..^3] + "y";
        }

        if (token.Length > 6 && token.EndsWith("ing", StringComparison.Ordinal))
        {
            return token[..^3];
        }

        if (token.Length > 5 && token.EndsWith("ed", StringComparison.Ordinal))
        {
            return token[..^2];
        }

        if (token.Length > 4 && token.EndsWith("es", StringComparison.Ordinal) &&
            (token.EndsWith("ches", StringComparison.Ordinal) ||
             token.EndsWith("shes", StringComparison.Ordinal) ||
             token.EndsWith("xes", StringComparison.Ordinal) ||
             token.EndsWith("ses", StringComparison.Ordinal)))
        {
            return token[..^2];
        }

        if (token.Length > 3 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal))
        {
            return token[..^1];
        }

        return token;
    }

    private static bool ContainsWholePhrase(string normalizedText, string phrase)
    {
        var index = normalizedText.IndexOf(phrase, StringComparison.Ordinal);
        while (index >= 0)
        {
            var leftOk = index == 0 || normalizedText[index - 1] == ' ';
            var rightIndex = index + phrase.Length;
            var rightOk = rightIndex == normalizedText.Length || normalizedText[rightIndex] == ' ';
            if (leftOk && rightOk)
            {
                return true;
            }

            index = normalizedText.IndexOf(phrase, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private sealed record QueryTerm(string Term, string Stem);

    private sealed record ParsedQuery(
        IReadOnlyList<QueryTerm> Terms,
        IReadOnlyList<string> Phrases,
        IReadOnlySet<string> IntentDomainSlugs);

    private sealed record TokenSet(
        IReadOnlySet<string> Terms,
        IReadOnlySet<string> Stems)
    {
        public static readonly TokenSet Empty = new(
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));
    }

    private sealed record ScoredCandidate(
        ToolMatchCandidate Candidate,
        int Score,
        IReadOnlySet<string> MatchedDistinctTerms,
        IReadOnlyList<string> MatchedUseCases,
        IReadOnlyList<string> MatchReasons,
        bool HasPrimaryTextMatch);
}
