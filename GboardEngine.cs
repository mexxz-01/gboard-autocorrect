using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace GboardAutocorrect {
    #region Windows SpellChecker COM Interop

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISpellCheckerFactory {
        IEnumString SupportedLanguages { get; }
        int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    internal class SpellCheckerFactory { }

    internal enum CORRECTIVE_ACTION {
        NONE = 0,
        GET_SUGGESTIONS = 1,
        REPLACE = 2,
        DELETE = 3
    }

    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISpellingError {
        uint StartIndex { get; }
        uint Length { get; }
        CORRECTIVE_ACTION CorrectiveAction { get; }
        string Replacement { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumSpellingError {
        [PreserveSig]
        int Next([MarshalAs(UnmanagedType.Interface)] out ISpellingError value);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISpellChecker {
        string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
        void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
        void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
        void AutoCorrect([MarshalAs(UnmanagedType.LPWStr)] string from, [MarshalAs(UnmanagedType.LPWStr)] string to);
        byte GetOptionValue([MarshalAs(UnmanagedType.LPWStr)] string optionId);
        IEnumString OptionIds { get; }
        string Id { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        string LocalizedName { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }

    #endregion

    public class SuggestionResult {
        public string TypedWord;
        public string[] Chips; // Up to 3 chips: [left, center, right]
        public bool CenterIsAutoCorrect;
        public string AutoCorrectTarget;
        public bool IsValidWord;
    }

    public class CommitResult {
        public bool ShouldReplace;
        public string Replacement;
        public bool IsShortcut;
    }

    public class GboardEngine : IDisposable {
        private readonly object _lock = new object();
        private ISpellChecker _spellChecker;
        private readonly AppSettings _settings;

        private readonly Dictionary<string, int> _freqRank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _freqWords = new List<string>();
        private readonly Dictionary<string, string> _exactFixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _apostropheHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _sessionIgnored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SuggestionResult> _cache = new Dictionary<string, SuggestionResult>(StringComparer.Ordinal);

        // QWERTY coordinates (row-staggered)
        private static readonly float[] KeyX = new float[128];
        private static readonly float[] KeyY = new float[128];
        private static readonly bool[] HasKeyCoord = new bool[128];

        static GboardEngine() {
            string[] rows = new string[] {
                "qwertyuiop",
                "asdfghjkl'",
                "zxcvbnm"
            };
            float[] offsets = new float[] { 0.0f, 0.25f, 0.75f };
            for (int r = 0; r < rows.Length; r++) {
                string row = rows[r];
                for (int c = 0; c < row.Length; c++) {
                    char ch = row[c];
                    KeyX[ch] = c + offsets[r];
                    KeyY[ch] = r;
                    HasKeyCoord[ch] = true;
                }
            }
        }

        public GboardEngine(AppSettings settings) {
            _settings = settings;
            InitSpellChecker();
            InitExactFixes();
            InitApostropheHints();
            InitFrequencyDictionary();
        }

        private void InitSpellChecker() {
            try {
                ISpellCheckerFactory factory = (ISpellCheckerFactory)new SpellCheckerFactory();
                string[] preferred = new string[] {
                    CultureInfo.CurrentUICulture.Name,
                    "en-US",
                    "en-GB",
                    "en"
                };
                foreach (string lang in preferred) {
                    if (string.IsNullOrEmpty(lang)) continue;
                    try {
                        if (factory.IsSupported(lang) != 0) {
                            _spellChecker = factory.CreateSpellChecker(lang);
                            break;
                        }
                    } catch { }
                }
            } catch {
                _spellChecker = null;
            }
        }

        public string ActiveLanguage {
            get {
                if (_spellChecker != null) {
                    try { return _spellChecker.LanguageTag; } catch { }
                }
                return "Built-in EN";
            }
        }

        public void ClearCache() {
            lock (_lock) {
                _cache.Clear();
            }
        }

        public void MarkSessionIgnored(string word) {
            if (string.IsNullOrEmpty(word)) return;
            lock (_lock) {
                _sessionIgnored.Add(word);
                _cache.Clear();
            }
        }

        public void AddPersonalWord(string word) {
            if (string.IsNullOrWhiteSpace(word)) return;
            string clean = word.Trim();
            lock (_lock) {
                _settings.PersonalWords.Add(clean);
                _sessionIgnored.Add(clean);
                if (_spellChecker != null) {
                    try { _spellChecker.Add(clean); } catch { }
                }
                _cache.Clear();
            }
        }

        public SuggestionResult Evaluate(string word) {
            if (string.IsNullOrEmpty(word)) {
                return new SuggestionResult {
                    TypedWord = "",
                    Chips = new string[0],
                    CenterIsAutoCorrect = false,
                    AutoCorrectTarget = null,
                    IsValidWord = true
                };
            }

            lock (_lock) {
                SuggestionResult cached;
                if (_cache.TryGetValue(word, out cached)) {
                    return cached;
                }

                SuggestionResult result = EvaluateInternal(word);
                if (_cache.Count > 1024) {
                    _cache.Clear();
                }
                _cache[word] = result;
                return result;
            }
        }

        public CommitResult EvaluateForCommit(string word, bool afterSentenceEnd) {
            CommitResult res = new CommitResult {
                ShouldReplace = false,
                Replacement = word,
                IsShortcut = false
            };
            if (string.IsNullOrEmpty(word)) return res;

            // 1. Custom user text shortcuts (exact match)
            string shortcutExpansion;
            lock (_lock) {
                if (_settings.Shortcuts.TryGetValue(word, out shortcutExpansion) &&
                    !string.Equals(shortcutExpansion, word, StringComparison.Ordinal)) {
                    res.ShouldReplace = true;
                    res.Replacement = shortcutExpansion;
                    res.IsShortcut = true;
                    return res;
                }
            }

            if (!IsEligibleForSpellCheck(word)) {
                return res;
            }

            // 2. Standalone "i" capitalization
            if (word == "i" && _settings.AutoCapI) {
                res.ShouldReplace = true;
                res.Replacement = "I";
                return res;
            }

            // 3. Evaluate spelling/autocorrect
            SuggestionResult eval = Evaluate(word);
            if (eval.CenterIsAutoCorrect && !string.IsNullOrEmpty(eval.AutoCorrectTarget)) {
                string target = eval.AutoCorrectTarget;
                if (afterSentenceEnd && _settings.AutoCapSentence) {
                    target = CapitalizeFirst(target);
                }
                if (!string.Equals(target, word, StringComparison.Ordinal)) {
                    res.ShouldReplace = true;
                    res.Replacement = target;
                    return res;
                }
            }

            // 4. Auto-capitalize start of sentence if word itself was valid lowercase
            if (afterSentenceEnd && _settings.AutoCapSentence && char.IsLower(word[0])) {
                string cap = CapitalizeFirst(word);
                if (!string.Equals(cap, word, StringComparison.Ordinal)) {
                    res.ShouldReplace = true;
                    res.Replacement = cap;
                    return res;
                }
            }

            return res;
        }

        private SuggestionResult EvaluateInternal(string word) {
            SuggestionResult empty = new SuggestionResult {
                TypedWord = word,
                Chips = new string[0],
                CenterIsAutoCorrect = false,
                AutoCorrectTarget = null,
                IsValidWord = true
            };

            if (!IsEligibleForSpellCheck(word)) {
                return empty;
            }

            // Personal dictionary or undone in this session
            if (_settings.PersonalWords.Contains(word) || _sessionIgnored.Contains(word)) {
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = new string[] { word },
                    CenterIsAutoCorrect = false,
                    AutoCorrectTarget = null,
                    IsValidWord = true
                };
            }

            // Custom shortcut preview in center chip
            string shortcutVal;
            if (_settings.Shortcuts.TryGetValue(word, out shortcutVal)) {
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = new string[] { word, shortcutVal },
                    CenterIsAutoCorrect = true,
                    AutoCorrectTarget = shortcutVal,
                    IsValidWord = false
                };
            }

            // Standalone "i"
            if (word == "i" && _settings.AutoCapI) {
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = new string[] { "i", "I", "I'm" },
                    CenterIsAutoCorrect = true,
                    AutoCorrectTarget = "I",
                    IsValidWord = false
                };
            }

            // Exact high-confidence Gboard contraction/typo map
            string exact;
            if (_exactFixes.TryGetValue(word, out exact)) {
                string cased = ApplyCasePreserving(word, exact);
                if (string.Equals(cased, word, StringComparison.Ordinal)) {
                    return new SuggestionResult {
                        TypedWord = word,
                        Chips = new string[] { word },
                        CenterIsAutoCorrect = false,
                        AutoCorrectTarget = null,
                        IsValidWord = true
                    };
                }
                List<string> chips = BuildExactChips(word, cased);
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = chips.ToArray(),
                    CenterIsAutoCorrect = true,
                    AutoCorrectTarget = cased,
                    IsValidWord = false
                };
            }

            // Single letter (other than i) -> only prefix completions, never auto-replace
            if (word.Length == 1) {
                List<string> prefixes = GetPrefixCompletions(word, 3);
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = prefixes.ToArray(),
                    CenterIsAutoCorrect = false,
                    AutoCorrectTarget = null,
                    IsValidWord = true
                };
            }

            // Check if already a valid word (embedded dict or Windows SpellChecker)
            bool isKnownValid = IsKnownValidWord(word);
            if (isKnownValid) {
                List<string> validChips = new List<string>();
                validChips.Add(word);

                // If it has an apostrophe twin like "ill" -> "I'll", offer it as a chip without auto-replacing
                string apoHint;
                if (_apostropheHints.TryGetValue(word, out apoHint)) {
                    validChips.Add(ApplyCasePreserving(word, apoHint));
                }

                // Add top prefix completions
                List<string> completions = GetPrefixCompletions(word, 3);
                foreach (string c in completions) {
                    if (validChips.Count >= 3) break;
                    if (!ContainsIgnoreCase(validChips, c)) {
                        validChips.Add(c);
                    }
                }

                // Reorder cleanly: [left=word, center=best hint/completion, right=next]
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = validChips.ToArray(),
                    CenterIsAutoCorrect = false,
                    AutoCorrectTarget = null,
                    IsValidWord = true
                };
            }

            // Word is NOT valid -> find best ranked candidates using QWERTY proximity + frequency + SpellChecker
            List<ScoredCandidate> ranked = RankCandidates(word);
            if (ranked.Count == 0) {
                return new SuggestionResult {
                    TypedWord = word,
                    Chips = new string[] { word },
                    CenterIsAutoCorrect = false,
                    AutoCorrectTarget = null,
                    IsValidWord = false
                };
            }

            ScoredCandidate top = ranked[0];
            double maxAutoDist = word.Length <= 2 ? 0.95 : (word.Length <= 4 ? 1.55 : 2.10);
            bool confident = top.Distance <= maxAutoDist;

            string topCased = ApplyCasePreserving(word, top.Word);

            // Gboard chip order: [TypedWord (left), BestAutoCorrect (center), 2ndBest (right)]
            List<string> chipList = new List<string>();
            chipList.Add(word);
            chipList.Add(topCased);
            if (ranked.Count > 1) {
                string second = ApplyCasePreserving(word, ranked[1].Word);
                if (!string.Equals(second, topCased, StringComparison.OrdinalIgnoreCase)) {
                    chipList.Add(second);
                }
            }
            if (chipList.Count < 3 && ranked.Count > 2) {
                string third = ApplyCasePreserving(word, ranked[2].Word);
                if (!ContainsIgnoreCase(chipList, third)) {
                    chipList.Add(third);
                }
            }

            return new SuggestionResult {
                TypedWord = word,
                Chips = chipList.ToArray(),
                CenterIsAutoCorrect = confident,
                AutoCorrectTarget = confident ? topCased : null,
                IsValidWord = false
            };
        }

        private List<string> BuildExactChips(string typed, string casedFix) {
            List<string> list = new List<string>();
            list.Add(typed);
            list.Add(casedFix);
            List<ScoredCandidate> more = RankCandidates(typed);
            foreach (ScoredCandidate m in more) {
                if (list.Count >= 3) break;
                string cand = ApplyCasePreserving(typed, m.Word);
                if (!ContainsIgnoreCase(list, cand)) {
                    list.Add(cand);
                }
            }
            return list;
        }

        public bool IsKnownValidWord(string word) {
            if (_freqRank.ContainsKey(word)) {
                return true;
            }

            if (_spellChecker != null) {
                try {
                    IEnumSpellingError errors = _spellChecker.Check(word);
                    if (errors != null) {
                        ISpellingError err;
                        int hr = errors.Next(out err);
                        if (hr != 0 || err == null) {
                            return true;
                        }
                        if (err.CorrectiveAction == CORRECTIVE_ACTION.NONE) {
                            return true;
                        }
                    }
                } catch {
                }
            }
            return false;
        }

        private class ScoredCandidate {
            public string Word;
            public double Score;
            public double Distance;
        }

        private List<ScoredCandidate> RankCandidates(string word) {
            string lower = word.ToLowerInvariant();
            Dictionary<string, bool> candidateSet = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            // 1. Candidates from Windows SpellChecker
            if (_spellChecker != null) {
                try {
                    IEnumString enumStr = _spellChecker.Suggest(word);
                    if (enumStr != null) {
                        string[] buf = new string[1];
                        IntPtr fetched = IntPtr.Zero;
                        int count = 0;
                        while (enumStr.Next(1, buf, fetched) == 0 && count < 12) {
                            string s = buf[0];
                            if (!string.IsNullOrEmpty(s) && s.IndexOf(' ') < 0) {
                                candidateSet[s] = true;
                            }
                            count++;
                        }
                    }
                } catch { }
            }

            // 2. Candidates from high-frequency dictionary (catches QWERTY fat-finger typos like "gppd" -> "good")
            int len = lower.Length;
            for (int i = 0; i < _freqWords.Count; i++) {
                string dictWord = _freqWords[i];
                int dLen = dictWord.Length;
                if (Math.Abs(dLen - len) > 2) continue;

                // Quick filter for speed: share at least 1 char or first/last proximity
                if (len >= 3 && dLen >= 3) {
                    if (!SharesAnyChar(lower, dictWord)) continue;
                }

                double dist = QwertyDamerauLevenshtein(lower, dictWord);
                if (dist <= 2.15) {
                    candidateSet[dictWord] = true;
                }
            }

            List<ScoredCandidate> results = new List<ScoredCandidate>();
            foreach (string cand in candidateSet.Keys) {
                string candLower = cand.ToLowerInvariant();
                double dist = QwertyDamerauLevenshtein(lower, candLower);

                // Frequency bonus: top words get up to 0.85 bonus
                double freqBonus = 0.0;
                int rank;
                if (_freqRank.TryGetValue(candLower, out rank)) {
                    freqBonus = Math.Max(0.05, 0.90 - (rank / 2500.0) * 0.85);
                }

                // Slight preference for same first character unless transposition
                double firstCharPenalty = 0.0;
                if (lower.Length > 0 && candLower.Length > 0 && lower[0] != candLower[0]) {
                    bool isTransposition = lower.Length >= 2 && candLower.Length >= 2 &&
                                           lower[0] == candLower[1] && lower[1] == candLower[0];
                    if (!isTransposition) {
                        firstCharPenalty = KeyDistance(lower[0], candLower[0]) * 0.18;
                    }
                }

                double score = (dist * 2.4) + firstCharPenalty - freqBonus;
                results.Add(new ScoredCandidate {
                    Word = cand,
                    Score = score,
                    Distance = dist
                });
            }

            results.Sort(delegate (ScoredCandidate a, ScoredCandidate b) {
                return a.Score.CompareTo(b.Score);
            });

            if (results.Count > 5) {
                results.RemoveRange(5, results.Count - 5);
            }
            return results;
        }

        private List<string> GetPrefixCompletions(string prefix, int maxCount) {
            List<string> res = new List<string>();
            string lower = prefix.ToLowerInvariant();
            for (int i = 0; i < _freqWords.Count && res.Count < maxCount; i++) {
                string w = _freqWords[i];
                if (w.Length > lower.Length && w.StartsWith(lower, StringComparison.Ordinal)) {
                    res.Add(ApplyCasePreserving(prefix, w));
                }
            }
            return res;
        }

        private static bool SharesAnyChar(string a, string b) {
            for (int i = 0; i < a.Length; i++) {
                if (b.IndexOf(a[i]) >= 0) return true;
            }
            return false;
        }

        private static double KeyDistance(char a, char b) {
            if (a == b) return 0.0;
            if (a < 128 && b < 128 && HasKeyCoord[a] && HasKeyCoord[b]) {
                float dx = KeyX[a] - KeyX[b];
                float dy = KeyY[a] - KeyY[b];
                return Math.Sqrt(dx * dx + dy * dy);
            }
            return 3.0;
        }

        public static double QwertyDamerauLevenshtein(string s, string t) {
            int n = s.Length;
            int m = t.Length;
            if (n == 0) return m;
            if (m == 0) return n;

            double[,] d = new double[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i * 0.85;
            for (int j = 0; j <= m; j++) d[0, j] = j * 0.85;

            for (int i = 1; i <= n; i++) {
                char sc = s[i - 1];
                for (int j = 1; j <= m; j++) {
                    char tc = t[j - 1];

                    double subCost = 0.0;
                    if (sc != tc) {
                        double kd = KeyDistance(sc, tc);
                        // Adjacent QWERTY key (~1.0-1.45) -> ~0.35-0.48 cost; far key -> ~0.90
                        subCost = Math.Min(0.95, 0.22 + kd * 0.24);
                    }

                    // Double-letter omission or extra repeat is a very common typo
                    double delCost = (i > 1 && s[i - 1] == s[i - 2]) ? 0.42 : 0.80;
                    double insCost = (j > 1 && t[j - 1] == t[j - 2]) ? 0.42 : 0.80;

                    double v1 = d[i - 1, j] + delCost;
                    double v2 = d[i, j - 1] + insCost;
                    double v3 = d[i - 1, j - 1] + subCost;
                    double min = v1 < v2 ? v1 : v2;
                    if (v3 < min) min = v3;

                    // Adjacent transposition ("teh" <-> "the")
                    if (i > 1 && j > 1 && s[i - 1] == t[j - 2] && s[i - 2] == t[j - 1]) {
                        double trans = d[i - 2, j - 2] + 0.40;
                        if (trans < min) min = trans;
                    }

                    d[i, j] = min;
                }
            }
            return d[n, m];
        }

        public static bool IsEligibleForSpellCheck(string word) {
            if (string.IsNullOrEmpty(word) || word.Length > 32) return false;

            bool hasLetter = false;
            int upperCount = 0;
            bool hasLower = false;

            for (int i = 0; i < word.Length; i++) {
                char c = word[i];
                if (char.IsDigit(c)) return false;
                if (c == '@' || c == '/' || c == '\\' || c == '_' || c == '.') return false;
                if (char.IsLetter(c)) {
                    hasLetter = true;
                    if (char.IsUpper(c)) upperCount++;
                    else hasLower = true;
                } else if (c != '\'') {
                    return false;
                }
            }

            if (!hasLetter) return false;

            // Skip CamelCase / internal uppercase identifiers like "iPhone", "myVar", "GitHub"
            if (hasLower && upperCount > 1) return false;
            if (hasLower && upperCount == 1 && !char.IsUpper(word[0])) return false;

            return true;
        }

        private static string ApplyCasePreserving(string original, string replacement) {
            if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(replacement)) return replacement;

            // Keep explicit I-contractions capitalized ("i'm" -> "I'm")
            if (replacement.StartsWith("I'", StringComparison.Ordinal) || replacement == "I") {
                if (IsAllUpper(original) && original.Length > 1) {
                    return replacement.ToUpperInvariant();
                }
                return replacement;
            }

            if (original.Length > 1 && IsAllUpper(original)) {
                return replacement.ToUpperInvariant();
            }

            if (char.IsUpper(original[0]) && char.IsLower(replacement[0])) {
                return char.ToUpper(replacement[0]) + replacement.Substring(1);
            }

            return replacement;
        }

        private static string CapitalizeFirst(string s) {
            if (string.IsNullOrEmpty(s)) return s;
            if (char.IsLower(s[0])) {
                return char.ToUpper(s[0]) + s.Substring(1);
            }
            return s;
        }

        private static bool IsAllUpper(string s) {
            bool anyLetter = false;
            for (int i = 0; i < s.Length; i++) {
                if (char.IsLetter(s[i])) {
                    anyLetter = true;
                    if (!char.IsUpper(s[i])) return false;
                }
            }
            return anyLetter;
        }

        private static bool ContainsIgnoreCase(List<string> list, string item) {
            for (int i = 0; i < list.Count; i++) {
                if (string.Equals(list[i], item, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void InitExactFixes() {
            string[,] pairs = new string[,] {
                // Contractions
                { "im", "I'm" }, { "ive", "I've" }, { "id", "I'd" },
                { "i'm", "I'm" }, { "i've", "I've" }, { "i'll", "I'll" }, { "i'd", "I'd" },
                { "dont", "don't" }, { "cant", "can't" }, { "wont", "won't" },
                { "didnt", "didn't" }, { "doesnt", "doesn't" }, { "isnt", "isn't" },
                { "arent", "aren't" }, { "wasnt", "wasn't" }, { "werent", "weren't" },
                { "havent", "haven't" }, { "hasnt", "hasn't" }, { "hadnt", "hadn't" },
                { "wouldnt", "wouldn't" }, { "couldnt", "couldn't" }, { "shouldnt", "shouldn't" },
                { "mustnt", "mustn't" }, { "neednt", "needn't" }, { "aint", "ain't" },
                { "youre", "you're" }, { "theyre", "they're" }, { "hes", "he's" }, { "shes", "she's" },
                { "thats", "that's" }, { "whats", "what's" }, { "heres", "here's" }, { "theres", "there's" },
                { "whos", "who's" }, { "wheres", "where's" }, { "whens", "when's" }, { "hows", "how's" }, { "whys", "why's" },
                { "youve", "you've" }, { "weve", "we've" }, { "theyve", "they've" },
                { "youll", "you'll" }, { "theyll", "they'll" },
                { "youd", "you'd" }, { "theyd", "they'd" },

                // High-frequency typos
                { "teh", "the" }, { "hte", "the" }, { "adn", "and" }, { "nad", "and" },
                { "taht", "that" }, { "tath", "that" }, { "waht", "what" }, { "whta", "what" },
                { "wiht", "with" }, { "wtih", "with" }, { "htis", "this" }, { "tihs", "this" },
                { "jsut", "just" }, { "jstu", "just" }, { "yuo", "you" }, { "oyu", "you" },
                { "ahve", "have" }, { "hvae", "have" }, { "form", "form" }, // valid word, never auto-fix
                { "fro", "for" }, { "fo", "of" }, { "ot", "to" },
                { "becuase", "because" }, { "beacuse", "because" }, { "becasue", "because" },
                { "definately", "definitely" }, { "definatly", "definitely" }, { "definetly", "definitely" },
                { "seperate", "separate" }, { "occured", "occurred" }, { "untill", "until" },
                { "wierd", "weird" }, { "freind", "friend" }, { "recieve", "receive" },
                { "beleive", "believe" }, { "acheive", "achieve" }, { "goverment", "government" },
                { "enviroment", "environment" }, { "tommorow", "tomorrow" }, { "tommorrow", "tomorrow" },
                { "necesary", "necessary" }, { "neccessary", "necessary" }, { "accomodate", "accommodate" },
                { "independant", "independent" }, { "arguement", "argument" },
                { "realy", "really" }, { "relly", "really" }, { "probaly", "probably" }, { "probly", "probably" },
                { "basicly", "basically" }, { "actualy", "actually" }, { "finaly", "finally" }, { "usally", "usually" },
                { "thier", "their" }, { "helo", "hello" }, { "helol", "hello" },
                { "gppd", "good" }, { "goood", "good" }, { "thansk", "thanks" }, { "thx", "thanks" },
                { "peopel", "people" }, { "poeple", "people" }, { "shoudl", "should" },
                { "woudl", "would" }, { "coudl", "could" }, { "knwo", "know" }, { "konw", "know" },
                { "tiem", "time" }, { "tmei", "time" }, { "liek", "like" }, { "lkie", "like" },
                { "mkae", "make" }, { "maek", "make" }, { "writting", "writing" }, { "wich", "which" },
                { "whcih", "which" }, { "abotu", "about" }, { "abuot", "about" },
                { "mesage", "message" }, { "mesages", "messages" }, { "qick", "quick" }, { "fxo", "fox" }
            };

            for (int i = 0; i < pairs.GetLength(0); i++) {
                string k = pairs[i, 0];
                string v = pairs[i, 1];
                if (!string.Equals(k, v, StringComparison.Ordinal)) {
                    _exactFixes[k] = v;
                }
            }
            // Remove risky 2-char abbreviations that might be intentional
            _exactFixes.Remove("fo");
            _exactFixes.Remove("ot");
            _exactFixes.Remove("id");
            _exactFixes.Remove("thx");
        }

        private void InitApostropheHints() {
            _apostropheHints["ill"] = "I'll";
            _apostropheHints["well"] = "we'll";
            _apostropheHints["hell"] = "he'll";
            _apostropheHints["shell"] = "she'll";
            _apostropheHints["were"] = "we're";
            _apostropheHints["wed"] = "we'd";
            _apostropheHints["shed"] = "she'd";
            _apostropheHints["id"] = "I'd";
            _apostropheHints["its"] = "it's";
            _apostropheHints["lets"] = "let's";
        }

        private void InitFrequencyDictionary() {
            // Top ~1,200 high-frequency English words ordered by general usage rank
            string raw =
                "the be to of and a in that have i it for not on with he as you do at this but his by from they we say her she or an will my one all would there their what so up out if about who get which go me when make can like time no just him know take people into year your good some could them see other than then now look only come its over think also back after use two how our work first well way even new want because any these give day most us " +
                "is are was were been has had did does doing made got went came took saw knew thought said told asked felt tried left kept put let seem seemed look looked found gave called mean meant set run ran walk talk write read play move live believe hold bring happen must write provide sit stand lose pay meet include continue set learn change lead understand watch follow stop create speak read allow add spend grow open walk win offer remember love consider appear buy wait serve die send expect build stay fall cut reach kill remain suggest raise pass sell require report decide pull " +
                "very much more many such great same different own small large big high low long short old young right left next early late hard easy true false real sure clear full free able bad best better worse worst sure ready possible important special common local social political public private national general major personal natural physical human modern available recent current certain " +
                "world life hand part child eye woman place work week case point government company number group problem fact home water room mother area money story month lot study book job word business issue side kind head house service friend father power hour game line end member law car city community name president team minute idea kid body information nothing ago lead social understand whether watch together already often always never sometimes usually really actually probably basically finally definitely literally seriously honestly totally completely especially " +
                "hello hi hey thanks thank please sorry welcome morning afternoon evening night today tomorrow yesterday tonight week weekend month year birthday congrats congratulations awesome cool nice great amazing wonderful fantastic terrible horrible fine okay ok yes yeah yep nope nah maybe perhaps " +
                "message messages email text chat phone call video audio photo picture image file folder document code program app software window screen keyboard mouse click button link website internet online server network wifi data database system error bug fix test build run check update install download upload search find save open close delete edit copy paste " +
                "quick brown fox jumps over lazy dog foxhound fast slow loud quiet bright dark hot cold warm cool clean dirty fresh sweet sour happy sad angry excited tired bored scared brave calm proud kind smart clever funny silly crazy busy free " +
                "person man men women children boy girl baby family parents mom dad brother sister husband wife son daughter cousin aunt uncle friend neighbor coworker boss teacher student doctor nurse driver chef artist writer player singer " +
                "food eat drink breakfast lunch dinner snack coffee tea water milk juice beer wine bread rice meat chicken fish egg cheese fruit apple banana orange pizza burger pasta salad soup cake cookie chocolate ice cream " +
                "house home apartment room kitchen bedroom bathroom office school university college hospital store shop market mall restaurant cafe hotel bank park street road avenue bridge station airport bus train plane car bike truck boat ship " +
                "morning noon midnight hour second minute clock calendar schedule meeting appointment deadline project task plan goal idea note list reminder " +
                "computer laptop desktop tablet monitor printer speaker headphone camera battery charger cable screen touch swipe type spell grammar sentence paragraph word letter character symbol space enter backspace shift control alt " +
                "money cash card bank account price cost pay paid free cheap expensive budget bill tax salary income profit loss deal offer sale discount order ship delivery package " +
                "music song album band movie film show series episode game level score win lose team match sport ball goal run jump swim fly drive ride travel trip vacation beach mountain forest river lake ocean island country state city town village " +
                "color red blue green yellow orange purple pink black white gray grey brown gold silver light dark " +
                "animal dog cat bird fish horse cow pig sheep goat chicken duck bear lion tiger elephant monkey rabbit mouse snake frog whale shark " +
                "weather sun sunny rain rainy cloud cloudy snow snowy wind windy storm thunder lightning fog warm cool freeze heat " +
                "health body head face hair eye ear nose mouth tooth teeth neck shoulder arm hand finger leg knee foot feet heart blood brain skin pain sick hurt medicine pill doctor " +
                "clothes shirt pants jeans dress skirt coat jacket hat shoes boots socks glasses watch bag pocket " +
                "thing things stuff way ways reason reasons result results answer answers question questions choice choices option options chance changes change experience experiences memory memories feeling feelings thought thoughts dream dreams hope hopes fear fears truth lie fact facts story stories news media " +
                "between among through during before after since while until unless although though however therefore because besides instead rather quite almost enough nearly barely hardly simply merely suddenly immediately quickly slowly carefully easily clearly naturally " +
                "everything everyone everybody everywhere anything anyone anybody anywhere nothing noone nobody nowhere something someone somebody somewhere another other others each every both either neither several enough plenty lots " +
                "always forever never ever once twice again soon already yet still early late recently lately currently previously originally eventually gradually " +
                "receive believe achieve separate definitely necessary accommodate independent argument environment government tomorrow weird friend until occurred happen happened happening happens " +
                "cannot couldn't wouldn't shouldn't didn't doesn't isn't aren't wasn't weren't haven't hasn't hadn't don't won't can't let's that's what's who's where's when's how's why's here's there's he's she's it's you're we're they're i'm i've i'll i'd you've we've they've you'll we'll they'll he'll she'll you'd we'd they'd he'd she'd ain't";

            string[] tokens = raw.Split(new char[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int rank = 0;
            for (int i = 0; i < tokens.Length; i++) {
                string w = tokens[i].Trim().ToLowerInvariant();
                if (w.Length == 0) continue;
                if (!_freqRank.ContainsKey(w)) {
                    _freqRank[w] = rank++;
                    _freqWords.Add(w);
                }
            }
        }

        public void Dispose() {
            if (_spellChecker != null) {
                try { Marshal.ReleaseComObject(_spellChecker); } catch { }
                _spellChecker = null;
            }
        }
    }
}
