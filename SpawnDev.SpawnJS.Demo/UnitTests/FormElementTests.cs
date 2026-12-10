using System;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary>
    /// Form-control wrappers read against real DOM elements.
    /// </summary>
    public static class FormElementTests
    {
        /// <summary>Registers this group's cases with the harness's async test wrapper.</summary>
        /// <param name="testAsync">The suite's TestAsync(name, body) helper.</param>
        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            var js = SpawnJSRuntime.Instance;

            await testAsync("HTMLSelectElement value, options and selection", () =>
            {
                using var select = js.Call<string, HTMLSelectElement>("document.createElement", "select");
                foreach (var v in new[] { "a", "b", "c" })
                {
                    using var o = js.Call<string, HTMLOptionElement>("document.createElement", "option");
                    o.Value = v;
                    o.Text = "Option " + v;
                    select.Add(o);
                }
                if (select.Length != 3) throw new Exception($"Length {select.Length}");
                if (select.Type != "select-one" || select.Multiple) throw new Exception($"Type {select.Type} / Multiple {select.Multiple}");
                select.Value = "b";
                if (select.Value != "b" || select.SelectedIndex != 1) throw new Exception($"Value {select.Value} / SelectedIndex {select.SelectedIndex}");
                select.Value = "nope";   // a value no option has selects nothing
                if (select.Value != "" || select.SelectedIndex != -1) throw new Exception($"unmatched value: Value '{select.Value}' / SelectedIndex {select.SelectedIndex}");
                using (var c = select.Item(2))
                {
                    if (c == null || c.Value != "c" || c.Text != "Option c" || c.Index != 2) throw new Exception($"Item(2) {c?.Value}/{c?.Text}/{c?.Index}");
                    c.Selected = true;
                }
                if (select.Value != "c") throw new Exception($"after Item(2).Selected: {select.Value}");
                select.Remove(0);
                if (select.Length != 2 || select.Value != "c") throw new Exception($"after Remove(0): Length {select.Length} / Value {select.Value}");
                return Task.CompletedTask;
            });

            await testAsync("HTMLSelectElement multiple: SelectedOptions", () =>
            {
                using var select = js.Call<string, HTMLSelectElement>("document.createElement", "select");
                select.Multiple = true;
                foreach (var v in new[] { "x", "y", "z" })
                {
                    using var o = js.Call<string, HTMLOptionElement>("document.createElement", "option");
                    o.Value = v;
                    o.Selected = v != "y";
                    select.Add(o);
                }
                if (select.Type != "select-multiple") throw new Exception($"Type {select.Type}");
                using var selected = select.SelectedOptions;
                if (selected.Length != 2) throw new Exception($"SelectedOptions.Length {selected.Length}");
                using var first = selected.Item<HTMLOptionElement>(0);
                using var second = selected.Item<HTMLOptionElement>(1);
                if (first?.Value != "x" || second?.Value != "z") throw new Exception($"selected {first?.Value},{second?.Value}");
                return Task.CompletedTask;
            });

            await testAsync("Element.GetAttributeNames and ShadowRoot.ActiveElement", () =>
            {
                using var document = js.Get<Document>("document");
                using var host = document.CreateElement<HTMLDivElement>("div");
                host.SetAttribute("data-a", "1");
                host.SetAttribute("title", "t");
                var names = host.GetAttributeNames();
                if (names.Length != 2 || names[0] != "data-a" || names[1] != "title") throw new Exception($"GetAttributeNames: {string.Join(",", names)}");
                document.Body!.Append(host);
                try
                {
                    using var shadow = host.AttachShadow(new AttachShadowRootOptions { Mode = "open" });
                    using var input = document.CreateElement<HTMLInputElement>("input");
                    shadow.Append(input);
                    if (shadow.ActiveElement != null) throw new Exception("ActiveElement before focus should be null");
                    input.Focus();
                    using var active = shadow.ActiveElement;
                    if (active == null || !active.IsSameNode(input)) throw new Exception("ShadowRoot.ActiveElement is not the focused input");
                }
                finally { host.Remove(); }
                return Task.CompletedTask;
            });

            await testAsync("HTMLOptionElement value falls back to its text", () =>
            {
                using var o = js.Call<string, HTMLOptionElement>("document.createElement", "option");
                o.Text = "plain";
                if (o.Value != "plain") throw new Exception($"Value without a value attribute: '{o.Value}'");
                o.Label = "L";
                o.DefaultSelected = true;
                o.Disabled = true;
                if (o.Label != "L" || !o.DefaultSelected || !o.Disabled) throw new Exception($"read back {o.Label}/{o.DefaultSelected}/{o.Disabled}");
                return Task.CompletedTask;
            });

            await testAsync("HTMLTextAreaElement value round-trips exactly", () =>
            {
                using var ta = js.Call<string, HTMLTextAreaElement>("document.createElement", "textarea");
                // newlines, <tags>, quotes, a backslash and $-patterns: nothing may be interpreted or normalised
                const string text = "line1\nList<int> x = \"q\";\\ $1 $& \U0001F4A1";
                ta.Value = text;
                if (ta.Value != text) throw new Exception($"Value {ta.Value}");
                if (ta.TextLength != text.Length) throw new Exception($"TextLength {ta.TextLength}, expected {text.Length}");
                ta.DefaultValue = "dv";
                if (ta.DefaultValue != "dv") throw new Exception($"DefaultValue {ta.DefaultValue}");
                return Task.CompletedTask;
            });

            await testAsync("HTMLTextAreaElement attributes round-trip", () =>
            {
                using var ta = js.Call<string, HTMLTextAreaElement>("document.createElement", "textarea");
                ta.Name = "user-prompt";
                ta.Placeholder = "Ask anything";
                ta.Rows = 4;
                ta.Cols = 33;
                ta.Wrap = "off";
                ta.MaxLength = 50;
                ta.ReadOnly = true;
                ta.Disabled = true;
                ta.Required = true;
                if (ta.Name != "user-prompt" || ta.Placeholder != "Ask anything" || ta.Rows != 4 || ta.Cols != 33
                    || ta.Wrap != "off" || ta.MaxLength != 50 || !ta.ReadOnly || !ta.Disabled || !ta.Required)
                    throw new Exception($"read back {ta.Name}/{ta.Placeholder}/{ta.Rows}/{ta.Cols}/{ta.Wrap}/{ta.MaxLength}/{ta.ReadOnly}/{ta.Disabled}/{ta.Required}");
                return Task.CompletedTask;
            });

            await testAsync("HTMLTextAreaElement selection and SetRangeText", () =>
            {
                using var ta = js.Call<string, HTMLTextAreaElement>("document.createElement", "textarea");
                ta.Value = "hello world";
                ta.SetSelectionRange(6, 11);
                if (ta.SelectionStart != 6 || ta.SelectionEnd != 11) throw new Exception($"selection {ta.SelectionStart}-{ta.SelectionEnd}");
                ta.SetRangeText("there");
                if (ta.Value != "hello there") throw new Exception($"after SetRangeText(replacement): {ta.Value}");
                ta.SetRangeText("HEY", 0, 5, "end");
                if (ta.Value != "HEY there") throw new Exception($"after SetRangeText(range): {ta.Value}");
                if (ta.SelectionStart != 3 || ta.SelectionEnd != 3) throw new Exception($"selectMode end -> {ta.SelectionStart}-{ta.SelectionEnd}");
                return Task.CompletedTask;
            });

            await testAsync("HTMLTextAreaElement.Form is the owning form, null when detached", () =>
            {
                using var ta = js.Call<string, HTMLTextAreaElement>("document.createElement", "textarea");
                if (ta.Form != null) throw new Exception("detached textarea reported a form");
                using var form = js.Call<string, HTMLFormElement>("document.createElement", "form");
                form.AppendChild(ta);
                using var owner = ta.Form;
                if (owner == null) throw new Exception("textarea inside a form reported no form");
                return Task.CompletedTask;
            });
        }
    }
}
