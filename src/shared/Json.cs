using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Rayline
{
    /// JSON that keeps the order of the fields and every number as it was written. A profile goes
    /// through here on its way to the core, and nothing in it may change by that.
    sealed class Json
    {
        public enum Kind { Null, Bool, Number, Text, List, Object }
        public Kind Is { get; private set; }
        string raw;
        bool yes;
        List<Json> items;
        List<KeyValuePair<string, Json>> fields;

        public static readonly Json Null = new Json { Is = Kind.Null };
        public static Json Object() { return new Json { Is = Kind.Object, fields = new List<KeyValuePair<string, Json>>() }; }
        public static Json List(params Json[] all) { return new Json { Is = Kind.List, items = new List<Json>(all) }; }
        public static Json Text(string text) { return text == null ? Null : new Json { Is = Kind.Text, raw = text }; }
        public static Json Number(long n) { return new Json { Is = Kind.Number, raw = n.ToString(CultureInfo.InvariantCulture) }; }
        public static Json Bool(bool b) { return new Json { Is = Kind.Bool, yes = b }; }

        public static implicit operator Json(string text) { return Text(text); }
        public static implicit operator Json(int n) { return Number(n); }
        public static implicit operator Json(long n) { return Number(n); }
        public static implicit operator Json(bool b) { return Bool(b); }

        /// Null for everything that is not there, so that questions can be chained.
        public Json this[string name]
        {
            get
            {
                if (Is == Kind.Object)
                    foreach (var f in fields) if (f.Key == name) return f.Value;
                return Null;
            }
            set
            {
                if (Is != Kind.Object) throw new InvalidOperationException();
                value = value ?? Null;
                for (int i = 0; i < fields.Count; i++)
                    if (fields[i].Key == name) { fields[i] = new KeyValuePair<string, Json>(name, value); return; }
                fields.Add(new KeyValuePair<string, Json>(name, value));
            }
        }
        public void Remove(string name) { if (Is == Kind.Object) fields.RemoveAll(f => f.Key == name); }
        public void Add(Json item) { items.Add(item); }
        public IEnumerable<Json> Items { get { return Is == Kind.List ? items : new List<Json>(); } }
        public IEnumerable<KeyValuePair<string, Json>> Fields
        {
            get { return Is == Kind.Object ? fields : new List<KeyValuePair<string, Json>>(); }
        }
        public int Count { get { return Is == Kind.List ? items.Count : Is == Kind.Object ? fields.Count : 0; } }
        public bool IsNull { get { return Is == Kind.Null; } }
        public string AsText { get { return Is == Kind.Text ? raw : null; } }
        public bool AsBool { get { return Is == Kind.Bool && yes; } }
        public long AsLong(long otherwise = 0)
        {
            long n;
            return Is == Kind.Number && long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n) ? n : otherwise;
        }

        // MARK: writing

        public override string ToString() { var b = new StringBuilder(); Write(b); return b.ToString(); }
        void Write(StringBuilder b)
        {
            switch (Is)
            {
                case Kind.Null: b.Append("null"); break;
                case Kind.Bool: b.Append(yes ? "true" : "false"); break;
                case Kind.Number: b.Append(raw); break;
                case Kind.Text: Quote(b, raw); break;
                case Kind.List:
                    b.Append('[');
                    for (int i = 0; i < items.Count; i++) { if (i > 0) b.Append(", "); items[i].Write(b); }
                    b.Append(']');
                    break;
                default:
                    b.Append('{');
                    for (int i = 0; i < fields.Count; i++)
                    {
                        if (i > 0) b.Append(", ");
                        Quote(b, fields[i].Key);
                        b.Append(": ");
                        fields[i].Value.Write(b);
                    }
                    b.Append('}');
                    break;
            }
        }
        static void Quote(StringBuilder b, string text)
        {
            b.Append('"');
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c == '\r') b.Append("\\r");
                else if (c == '\t') b.Append("\\t");
                else if (c < ' ' || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c))
                    b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(c);
            }
            b.Append('"');
        }

        // MARK: reading

        public static Json Parse(string text)
        {
            int at = 0;
            if (text.Length > 0 && text[0] == '\uFEFF') at = 1;
            var value = Read(text, ref at, 0);
            Space(text, ref at);
            if (at != text.Length) throw new FormatException("JSON");
            return value;
        }
        /// Null if it is none.
        public static Json TryParse(string text)
        {
            try { return text == null ? null : Parse(text); } catch (FormatException) { return null; }
        }
        static void Space(string t, ref int at)
        {
            while (at < t.Length && (t[at] == ' ' || t[at] == '\n' || t[at] == '\r' || t[at] == '\t')) at++;
        }
        static Json Read(string t, ref int at, int depth)
        {
            if (depth > 64) throw new FormatException("JSON");
            Space(t, ref at);
            if (at >= t.Length) throw new FormatException("JSON");
            char c = t[at];
            if (c == '{')
            {
                var o = Object();
                at++;
                Space(t, ref at);
                if (at < t.Length && t[at] == '}') { at++; return o; }
                while (true)
                {
                    Space(t, ref at);
                    string name = ReadText(t, ref at);
                    Space(t, ref at);
                    Expect(t, ref at, ':');
                    foreach (var f in o.fields) if (f.Key == name) throw new FormatException("JSON");
                    o.fields.Add(new KeyValuePair<string, Json>(name, Read(t, ref at, depth + 1)));
                    Space(t, ref at);
                    if (at < t.Length && t[at] == ',') { at++; continue; }
                    Expect(t, ref at, '}');
                    return o;
                }
            }
            if (c == '[')
            {
                var l = List();
                at++;
                Space(t, ref at);
                if (at < t.Length && t[at] == ']') { at++; return l; }
                while (true)
                {
                    l.items.Add(Read(t, ref at, depth + 1));
                    Space(t, ref at);
                    if (at < t.Length && t[at] == ',') { at++; continue; }
                    Expect(t, ref at, ']');
                    return l;
                }
            }
            if (c == '"') return Text(ReadText(t, ref at));
            foreach (var word in new[] { "true", "false", "null" })
                if (string.CompareOrdinal(t, at, word, 0, word.Length) == 0)
                {
                    at += word.Length;
                    return word == "null" ? Null : Bool(word == "true");
                }
            int from = at;
            while (at < t.Length && "+-.0123456789eE".IndexOf(t[at]) >= 0) at++;
            double d;
            string number = t.Substring(from, at - from);
            if (number.Length == 0 || !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON");
            return new Json { Is = Kind.Number, raw = number };
        }
        static void Expect(string t, ref int at, char c)
        {
            if (at >= t.Length || t[at] != c) throw new FormatException("JSON");
            at++;
        }
        static string ReadText(string t, ref int at)
        {
            Expect(t, ref at, '"');
            var b = new StringBuilder();
            while (true)
            {
                if (at >= t.Length) throw new FormatException("JSON");
                char c = t[at++];
                if (c == '"') return b.ToString();
                if (c < ' ') throw new FormatException("JSON");
                if (c != '\\') { b.Append(c); continue; }
                if (at >= t.Length) throw new FormatException("JSON");
                c = t[at++];
                int known = "\"\\/bfnrt".IndexOf(c);
                if (known >= 0) { b.Append("\"\\/\b\f\n\r\t"[known]); continue; }
                int code;
                if (c != 'u' || at + 4 > t.Length ||
                    !int.TryParse(t.Substring(at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                    throw new FormatException("JSON");
                b.Append((char)code);
                at += 4;
            }
        }
    }
}
