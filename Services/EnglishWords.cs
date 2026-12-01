namespace MpcHcVideoEditor.Services;

/// <summary>
/// Words that are already English, so a downloaded language list is not
/// allowed to "translate" them into something else.
/// </summary>
/// <remarks>
/// <para>
/// The language lists are whole dictionaries, and a dictionary of a European
/// language is full of words spelled exactly like English ones that mean
/// something else. The Spanish list carries <c>vid,vine</c> — "vid" is a
/// grapevine — so every file with the usual abbreviation for "video" in its
/// name came out saying "vine". Spanish alone also offers "pan" (bread),
/// "once" (eleven), "red" (net), "son" (they are), "sin" (without) and "mar"
/// (sea).
/// </para>
/// <para>
/// There is no way to tell from the word itself which language a filename is
/// written in, so the rule is the cautious one: a word that is already
/// English is left alone. Nothing is lost — the English for an English word
/// is the word.
/// </para>
/// <para>
/// This applies only to the downloaded lists. The user's own translations.txt
/// is a deliberate instruction and overrules everything, this included.
/// </para>
/// </remarks>
public static class EnglishWords
{
    /// <summary>Whether <paramref name="word"/> is one to leave alone. Lower case, accents already dropped.</summary>
    public static bool Contains(string word) => Set.Contains(word);

    private static readonly HashSet<string> Set = new(StringComparer.Ordinal)
    {
        // Grammar: articles, prepositions, conjunctions, pronouns.
        "a", "an", "the", "and", "or", "but", "if", "of", "to", "in", "on", "at",
        "by", "for", "from", "with", "into", "onto", "over", "under", "above",
        "below", "up", "down", "out", "off", "about", "after", "before",
        "between", "during", "through", "across", "around", "near", "than",
        "then", "so", "as", "not", "no", "yes", "nor", "yet", "per", "via",
        "i", "me", "my", "mine", "we", "us", "our", "ours", "you", "your",
        "yours", "he", "him", "his", "she", "her", "hers", "it", "its", "they",
        "them", "their", "this", "that", "these", "those", "who", "whom",
        "whose", "what", "which", "when", "where", "why", "how", "all", "any",
        "some", "each", "every", "both", "few", "many", "more", "most",
        "other", "others", "same", "such", "own", "none", "one", "ones",

        // Verbs.
        "be", "am", "is", "are", "was", "were", "been", "being", "have", "has",
        "had", "do", "does", "did", "done", "go", "goes", "going", "went",
        "gone", "come", "comes", "came", "get", "gets", "got", "make", "makes",
        "made", "take", "takes", "took", "taken", "see", "sees", "saw", "seen",
        "know", "knows", "knew", "think", "want", "use", "uses", "used",
        "find", "found", "give", "gives", "gave", "tell", "told", "work",
        "works", "call", "calls", "try", "tries", "ask", "need", "needs",
        "feel", "feels", "become", "leave", "leaves", "put", "mean", "means",
        "keep", "keeps", "let", "lets", "begin", "seem", "help", "talk",
        "turn", "turns", "start", "starts", "show", "shows", "hear", "play",
        "plays", "run", "runs", "move", "moves", "live", "lives", "believe",
        "bring", "happen", "write", "writes", "sit", "sits", "stand", "lose",
        "pay", "pays", "meet", "meets", "include", "continue", "set", "sets",
        "learn", "change", "changes", "lead", "leads", "watch", "follow",
        "stop", "stops", "create", "speak", "read", "reads", "spend", "grow",
        "open", "opens", "walk", "win", "wins", "teach", "offer", "wait",
        "serve", "die", "dies", "send", "sends", "build", "stay", "fall",
        "cut", "cuts", "reach", "remain", "sell", "sells", "sale", "buy",
        "save", "saves", "pass", "fail", "load", "mix", "mixes", "ride",
        "rides", "roll", "rolls", "jump", "dance", "sing", "sings", "laugh",
        "cry", "cries", "fight", "fights", "touch", "taste", "smell", "wear",
        "wears", "hold", "holds", "pull", "pulls", "push", "pushes", "throw",
        "catch", "drop", "drops", "break", "breaks", "burn", "burns", "blow",
        "shine", "swim", "fly", "flies", "drive", "drives", "ride", "rest",
        "sleep", "wake", "eat", "eats", "drink", "cook", "clean", "cleans",
        "wash", "fix", "fixes", "paint", "draw", "print", "prints", "share",
        "shares", "like", "likes", "hate", "hates", "miss", "misses", "wish",
        "hope", "hopes", "care", "cares", "mind", "minds", "note", "notes",

        // Common nouns.
        "time", "times", "year", "years", "people", "way", "ways", "day",
        "days", "man", "men", "thing", "things", "woman", "women", "life",
        "child", "children", "world", "school", "state", "states", "family",
        "student", "group", "groups", "country", "problem", "hand", "hands",
        "part", "parts", "place", "places", "case", "cases", "week", "weeks",
        "company", "system", "program", "question", "government", "number",
        "numbers", "night", "nights", "point", "points", "home", "water",
        "room", "rooms", "mother", "area", "areas", "money", "story",
        "stories", "fact", "facts", "month", "months", "lot", "lots", "right",
        "rights", "study", "book", "books", "eye", "eyes", "job", "jobs",
        "word", "words", "business", "issue", "issues", "side", "sides",
        "kind", "kinds", "head", "heads", "house", "service", "friend",
        "friends", "father", "power", "hour", "hours", "game", "games",
        "line", "lines", "end", "ends", "member", "law", "laws", "car",
        "cars", "city", "name", "names", "team", "teams", "minute",
        "minutes", "idea", "ideas", "kid", "kids", "body", "back", "parent",
        "face", "faces", "level", "levels", "office", "door", "doors",
        "health", "person", "art", "arts", "war", "wars", "history", "party",
        "parties", "result", "results", "morning", "reason", "reasons",
        "research", "girl", "girls", "guy", "guys", "moment", "air",
        "teacher", "force", "education", "foot", "feet", "boy", "boys",
        "age", "ages", "college", "interest", "death", "course", "someone",
        "experience", "class", "classes", "control", "field", "fields",
        "role", "roles", "rate", "rates", "heart", "hearts", "leader",
        "light", "lights", "voice", "voices", "wife", "police", "price",
        "prices", "report", "reports", "decision", "son", "sons", "view",
        "views", "love", "road", "roads", "arm", "arms", "difference",
        "value", "values", "building", "action", "actions", "model",
        "models", "season", "seasons", "society", "tax", "taxes", "director",
        "position", "player", "players", "record", "records", "paper",
        "papers", "space", "ground", "form", "forms", "event", "events",
        "matter", "center", "centre", "couple", "site", "sites", "project",
        "activity", "star", "stars", "table", "tables", "court", "shot",
        "shots", "list", "lists", "bank", "banks", "animal", "animals",
        "sun", "moon", "sea", "seas", "sky", "fire", "ice", "snow", "rain",
        "wind", "tree", "trees", "rock", "rocks", "sand", "river", "lake",
        "hill", "hills", "farm", "farms", "beach", "island", "mountain",
        "forest", "garden", "park", "parks", "street", "town", "village",
        "church", "hotel", "bar", "bars", "club", "clubs", "store", "shop",
        "shops", "market", "food", "bread", "meat", "fish", "milk", "wine",
        "beer", "tea", "coffee", "sugar", "salt", "rice", "egg", "eggs",
        "fruit", "apple", "orange", "lemon", "pan", "pot", "cup", "cups",
        "plate", "glass", "knife", "fork", "spoon", "chair", "bed", "wall",
        "walls", "floor", "roof", "window", "windows", "key", "keys", "lock",
        "box", "boxes", "bag", "bags", "hat", "shoe", "shoes", "dress",
        "shirt", "coat", "ring", "rings", "gift", "gifts", "toy", "toys",
        "ball", "balls", "bike", "boat", "boats", "train", "plane", "bus",
        "truck", "ship", "ships", "machine", "engine", "motor", "tool",
        "tools", "metal", "glass", "stone", "wood", "paper", "cloth", "skin",
        "hair", "blood", "bone", "bones", "nose", "mouth", "ear", "ears",
        "tooth", "teeth", "leg", "legs", "knee", "finger", "dog", "dogs",
        "cat", "cats", "bird", "birds", "horse", "cow", "pig", "sheep",
        "bear", "bears", "lion", "wolf", "mouse", "snake", "bee", "bees",
        "ant", "fly", "flies", "egg", "nest", "wing", "wings", "tail",

        // Media and filename shorthand, where the collisions bite hardest.
        "video", "videos", "vid", "vids", "audio", "image", "images", "photo",
        "photos", "picture", "pictures", "pic", "pics", "clip", "clips",
        "scene", "scenes", "track", "tracks", "sound", "sounds", "screen",
        "camera", "cam", "cams", "frame", "frames", "film", "films", "movie",
        "movies", "show", "shows", "episode", "series", "season", "part",
        "disc", "disk", "file", "files", "folder", "data", "demo", "intro",
        "outro", "test", "tests", "draft", "copy", "copies", "edit", "edits",
        "raw", "final", "master", "mix", "remix", "trailer", "preview",
        "sample", "backup", "archive", "temp", "misc", "other", "new", "old",

        // Adjectives, colours, sizes.
        "best", "better", "worst", "worse", "good", "bad", "great", "top",
        "hot", "cold", "warm", "cool", "big", "small", "large", "little",
        "long", "short", "high", "low", "tall", "deep", "wide", "narrow",
        "fast", "slow", "quick", "easy", "hard", "soft", "strong", "weak",
        "light", "dark", "bright", "clear", "clean", "dirty", "full",
        "empty", "open", "closed", "free", "busy", "ready", "sure", "true",
        "false", "real", "total", "normal", "general", "natural", "central",
        "local", "social", "special", "personal", "original", "capital",
        "mental", "moral", "oral", "rural", "vital", "legal", "final",
        "simple", "double", "triple", "single", "multi", "super", "mini",
        "major", "minor", "main", "extra", "plus", "basic", "public",
        "private", "secret", "active", "direct", "exact", "perfect",
        "complete", "entire", "whole", "half", "first", "second", "third",
        "last", "next", "final", "early", "late", "young", "fresh", "wild",
        "quiet", "loud", "nice", "fine", "pretty", "beautiful", "ugly",
        "funny", "serious", "famous", "popular", "important", "possible",
        "red", "blue", "green", "black", "white", "gray", "grey", "gold",
        "silver", "pink", "purple", "brown", "yellow", "rose", "violet",

        // Numbers, days, months.
        "zero", "one", "two", "three", "four", "five", "six", "seven",
        "eight", "nine", "ten", "eleven", "twelve", "twenty", "thirty",
        "forty", "fifty", "hundred", "thousand", "million", "billion",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday",
        "sunday", "january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december",

        // Short words that are English and are also whole words elsewhere.
        "sin", "mar", "son", "once", "dime", "mesa", "sierra", "plaza",
        "patio", "media", "solo", "piano", "radio", "studio", "video",
        "arena", "drama", "data", "era", "idea", "opera", "panda", "pasta",
        "pizza", "salsa", "soda", "sofa", "taco", "vista", "zone", "menu",
        "cafe", "chef", "genre", "ballet", "beret", "debut", "elite",
        "fiance", "garage", "image", "machine", "mirage", "montage",
        "nature", "page", "phase", "phrase", "plus", "police", "prime",
        "pure", "rare", "route", "scene", "science", "service", "signal",
        "silence", "simple", "site", "size", "sort", "sport", "square",
        "stable", "style", "suite", "table", "terrible", "theatre", "title",
        "ton", "tour", "train", "transport", "type", "union", "unique",
        "unit", "usage", "vague", "verse", "version", "veto", "visa",
        "vision", "visit", "vote", "voyage",
    };
}
