using SpawnDev.SpawnJS;
using SpawnDev.SpawnJS.JSObjects;
namespace SpawnDev.SpawnJS.JSObjects
{
    /// <summary>
    /// The HTMLSelectElement interface represents a &lt;select&gt; HTML Element.<br/>
    /// https://developer.mozilla.org/en-US/docs/Web/API/HTMLSelectElement
    /// </summary>
    public class HTMLSelectElement : HTMLElement
    {
        /// <summary>
        /// Deserialization constructor
        /// </summary>
        /// <param name="_ref"></param>
        public HTMLSelectElement(SpawnJSObjectReference _ref) : base(_ref) { }
        /// <summary>
        /// The value of the first selected &lt;option&gt; element, or an empty string if none is selected. Setting it selects
        /// the first option with that value; a value no option has selects nothing.
        /// </summary>
        public string Value { get => JSRef!.Get<string>("value"); set => JSRef!.Set("value", value); }
        /// <summary>
        /// The form control's type: "select-multiple" when the multiple attribute is present, otherwise "select-one".
        /// </summary>
        public string Type => JSRef!.Get<string>("type");
        /// <summary>
        /// Reflects the multiple attribute: whether more than one option can be selected.
        /// </summary>
        public bool Multiple { get => JSRef!.Get<bool>("multiple"); set => JSRef!.Set("multiple", value); }
        /// <summary>
        /// The &lt;option&gt; elements of the control, in document order (an HTMLOptionsCollection).
        /// </summary>
        public HTMLCollection Options => JSRef!.Get<HTMLCollection>("options");
        /// <summary>
        /// The &lt;option&gt; elements that are currently selected.
        /// </summary>
        public HTMLCollection SelectedOptions => JSRef!.Get<HTMLCollection>("selectedOptions");
        /// <summary>
        /// The index of the first selected &lt;option&gt; element, or -1 if none is selected.
        /// </summary>
        public int SelectedIndex { get => JSRef!.Get<int>("selectedIndex"); set => JSRef!.Set("selectedIndex", value); }
        /// <summary>
        /// The number of &lt;option&gt; elements in the control.
        /// </summary>
        public int Length { get => JSRef!.Get<int>("length"); set => JSRef!.Set("length", value); }
        /// <summary>
        /// The element's name attribute.
        /// </summary>
        public string Name { get => JSRef!.Get<string>("name"); set => JSRef!.Set("name", value); }
        /// <summary>
        /// The element's size attribute: the number of visible rows (0 or 1 renders a drop-down).
        /// </summary>
        public int Size { get => JSRef!.Get<int>("size"); set => JSRef!.Set("size", value); }
        /// <summary>
        /// The element's disabled attribute.
        /// </summary>
        public bool Disabled { get => JSRef!.Get<bool>("disabled"); set => JSRef!.Set("disabled", value); }
        /// <summary>
        /// The element's required attribute.
        /// </summary>
        public bool Required { get => JSRef!.Get<bool>("required"); set => JSRef!.Set("required", value); }
        /// <summary>
        /// The &lt;option&gt; at <paramref name="index"/>, or null when out of range.
        /// </summary>
        public HTMLOptionElement? Item(int index) => JSRef!.Call<int, HTMLOptionElement?>("item", index);
        /// <summary>
        /// Adds an &lt;option&gt; (or &lt;optgroup&gt;) to the end of the control.
        /// </summary>
        public void Add(HTMLElement element) => JSRef!.CallVoid("add", element);
        /// <summary>
        /// Adds an &lt;option&gt; (or &lt;optgroup&gt;) before the item at <paramref name="beforeIndex"/>.
        /// </summary>
        public void Add(HTMLElement element, int beforeIndex) => JSRef!.CallVoid("add", element, beforeIndex);
        /// <summary>
        /// Removes the &lt;option&gt; at <paramref name="index"/>.
        /// </summary>
        public void Remove(int index) => JSRef!.CallVoid("remove", index);
        /// <summary>
        /// Checks the element's validity constraints.
        /// </summary>
        public bool CheckValidity() => JSRef!.Call<bool>("checkValidity");
        /// <summary>
        /// Sets a custom validity message; an empty string clears it.
        /// </summary>
        public void SetCustomValidity(string message) => JSRef!.CallVoid("setCustomValidity", message);
    }
}
