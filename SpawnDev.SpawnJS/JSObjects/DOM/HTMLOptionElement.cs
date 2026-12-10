using SpawnDev.SpawnJS;
using SpawnDev.SpawnJS.JSObjects;
namespace SpawnDev.SpawnJS.JSObjects
{
    /// <summary>
    /// The HTMLOptionElement interface represents &lt;option&gt; elements.<br/>
    /// https://developer.mozilla.org/en-US/docs/Web/API/HTMLOptionElement
    /// </summary>
    public class HTMLOptionElement : HTMLElement
    {
        /// <summary>
        /// Deserialization constructor
        /// </summary>
        /// <param name="_ref"></param>
        public HTMLOptionElement(SpawnJSObjectReference _ref) : base(_ref) { }
        /// <summary>
        /// The value submitted with the form: the value attribute, or the option's text when there is none.
        /// </summary>
        public string Value { get => JSRef!.Get<string>("value"); set => JSRef!.Set("value", value); }
        /// <summary>
        /// The text content of the option.
        /// </summary>
        public string Text { get => JSRef!.Get<string>("text"); set => JSRef!.Set("text", value); }
        /// <summary>
        /// The label attribute, or the option's text when there is none.
        /// </summary>
        public string Label { get => JSRef!.Get<string>("label"); set => JSRef!.Set("label", value); }
        /// <summary>
        /// Whether the option is currently selected.
        /// </summary>
        public bool Selected { get => JSRef!.Get<bool>("selected"); set => JSRef!.Set("selected", value); }
        /// <summary>
        /// Reflects the selected attribute: whether the option is selected by default.
        /// </summary>
        public bool DefaultSelected { get => JSRef!.Get<bool>("defaultSelected"); set => JSRef!.Set("defaultSelected", value); }
        /// <summary>
        /// The element's disabled attribute.
        /// </summary>
        public bool Disabled { get => JSRef!.Get<bool>("disabled"); set => JSRef!.Set("disabled", value); }
        /// <summary>
        /// The position of the option within its &lt;select&gt;'s option list, or 0 when it has none.
        /// </summary>
        public int Index => JSRef!.Get<int>("index");
    }
}
