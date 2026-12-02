using System.Diagnostics.CodeAnalysis;
using System.Collections;

namespace SpawnDev.SpawnJS.JSObjects
{
    /// <summary>
    /// A Javascript Array whose items are read as <typeparamref name="TArrayItem"/>.<br/>
    /// The indexer, <see cref="GetItem"/> and <see cref="At"/> read one live item per call.<br/>
    /// <see cref="ToArray()"/>, the ranged <see cref="ToArray(int, int)"/> and foreach each read the array in ONE
    /// interop call. foreach enumerates a snapshot taken when it starts, the same as iterating ToArray().
    /// </summary>
    /// <typeparam name="TArrayItem">The type each item is marshalled to</typeparam>
    public class Array<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TArrayItem> : Array, IEnumerable<TArrayItem>
    {
        #region IEnumerable
        /// <summary>
        /// Enumerates a snapshot of the array, read in one interop call when enumeration starts (the same as iterating <see cref="ToArray()"/>).
        /// </summary>
        public IEnumerator<TArrayItem> GetEnumerator() => ((IEnumerable<TArrayItem>)ToArray()).GetEnumerator();
        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        #endregion
        /// <summary>
        /// Explicit cast to .Net array
        /// </summary>
        /// <param name="array"></param>
        public static explicit operator TArrayItem[]?(Array<TArrayItem>? array) => array == null ? null : array.ToArray();
        /// <summary>
        /// Explicit cast to .Net List
        /// </summary>
        public static explicit operator List<TArrayItem>?(Array<TArrayItem>? array) => array == null ? null : array.ToList();
        #region Enumerable like
        /// <summary>
        /// Returns first or default
        /// </summary>
        /// <returns></returns>
        public TArrayItem FirstOrDefault() => Length > 0 ? At(0) : default(TArrayItem)!;
        /// <summary>
        /// Returns last or default
        /// </summary>
        /// <returns></returns>
        public TArrayItem LastOrDefault() => Length > 0 ? At(Length - 1) : default(TArrayItem)!;
        /// <summary>
        /// Returns the array as a .Net List
        /// </summary>
        /// <returns></returns>
        public List<TArrayItem> ToList() => ToArray().ToList();
        /// <summary>
        /// Returns the array as a .Net Array
        /// </summary>
        /// <returns></returns>
        public TArrayItem[] ToArray() => JSRef!.As<TArrayItem[]>();
        /// <summary>
        /// Returns the array as a .Net Array
        /// </summary>
        /// <param name="start">Zero-based index of the first element. Must not be negative.</param>
        /// <param name="count">The number of elements to read. Must not be negative. A range that runs past the end returns only the elements that exist.</param>
        /// <returns></returns>
        /// <remarks>One interop call: the range is taken with JS slice() and marshalled as a single array, not read element by element.</remarks>
        public TArrayItem[] ToArray(int start, int count) => JSRef!.Call<int, int, TArrayItem[]>("slice", start, SliceEnd(start, count));
        /// <summary>
        /// Returns the array as a .Net List
        /// </summary>
        /// <param name="start">Zero-based index of the first element. Must not be negative.</param>
        /// <param name="count">The number of elements to read. Must not be negative. A range that runs past the end returns only the elements that exist.</param>
        /// <returns></returns>
        /// <remarks>One interop call: the range is taken with JS slice() and marshalled as a single array, not read element by element.</remarks>
        public List<TArrayItem> ToList(int start, int count) => ToArray(start, count).ToList();
        #endregion
        /// <summary>
        /// Returns the array item at the given index
        /// </summary>
        /// <param name="index"></param>
        /// <returns>TArrayItem</returns>
        public TArrayItem this[int index]
        {
            get => GetItem(index);
            set => SetItem(index, value);
        }
        /// <summary>
        /// Deserialization constructor
        /// </summary>
        /// <param name="_ref"></param>
        public Array(SpawnJSObjectReference _ref) : base(_ref) { }
        /// <summary>
        /// The Array() constructor creates Array objects.
        /// </summary>
        public Array() : base(JS.New(nameof(Array))) { }
        /// <summary>
        /// The Array() constructor creates Array objects.
        /// </summary>
        /// <param name="length">If the only argument passed to the Array constructor is an integer between 0 and 232 - 1 (inclusive), this returns a new JavaScript array with its length property set to that number (Note: this implies an array of arrayLength empty slots, not slots with actual undefined values — see sparse arrays).</param>
        public Array(uint length) : base(JS.New(nameof(Array), length)) { }
        /// <summary>
        /// The Array() constructor creates Array objects.
        /// </summary>
        /// <param name="values">A JavaScript array is initialized with the given elements, except in the case where a single argument is passed to the Array constructor and that argument is a number (see the arrayLength parameter below). Note that this special case only applies to JavaScript arrays created with the Array constructor, not array literals created with the square bracket syntax.</param>
        public Array(params TArrayItem[] values) : base(JS.NewApply(nameof(Array), values == null ? null : values.Select(o => (object?)o).ToArray())) { }
        /// <summary>
        /// The Array.of() static method creates a new Array instance from a variable number of arguments, regardless of number or type of the arguments.
        /// </summary>
        /// <param name="values"></param>
        /// <returns></returns>
        public static Array Of(params TArrayItem[] values) => new Array(values);
        /// <summary>
        /// Adds one or more elements to the end of an array, and returns the new length of the array.
        /// </summary>
        /// <param name="value"></param>
        public void Push(TArrayItem value) => JSRef!.CallVoid("push", value);
        /// <summary>
        /// Adds one or more elements to the front of an array, and returns the new length of the array.
        /// </summary>
        /// <param name="value"></param>
        public void Unshift(TArrayItem value) => JSRef!.CallVoid("unshift", value);
        /// <summary>
        /// Returns the array item at the given index. Accepts negative integers, which count back from the last item.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public TArrayItem At(int index) => JSRef!.Call<int, TArrayItem>("at", index);
        /// <summary>
        /// Removes the last element from an array and returns that element.
        /// </summary>
        /// <returns></returns>
        public TArrayItem Pop() => JSRef!.Call<TArrayItem>("pop");
        /// <summary>
        /// Removes the first element from an array and returns that element.
        /// </summary>
        /// <returns></returns>
        public TArrayItem Shift() => JSRef!.Call<TArrayItem>("shift");
        /// <summary>
        /// Set the value at the given index
        /// </summary>
        /// <param name="index"></param>
        /// <param name="value"></param>
        public void SetItem(int index, TArrayItem value) => JSRef!.Set(index, value);
        /// <summary>
        /// Returns the array item at the given index. Returns default TArrayItem for negative numbers (unlike at())
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public TArrayItem GetItem(int index) => JSRef!.Get<TArrayItem>(index);
        /// <summary>
        /// Returns a new array that is the calling array joined with other array(s) and/or value(s).
        /// </summary>
        /// <param name="array"></param>
        /// <returns></returns>
        public Array<TArrayItem> Concat(Array<TArrayItem> array) => JSRef!.Call<Array<TArrayItem>, Array<TArrayItem>>("concat", array);
        /// <summary>
        /// Returns a new array containing the results of invoking a function on every element in the calling array.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <param name="mapTo"></param>
        /// <returns></returns>
        public Array<TResult> Map<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TResult>(Func<TArrayItem, TResult> mapTo)
        {
            using var cb = Callback.Create(mapTo);
            return JSRef!.Call<FuncCallback<TArrayItem, TResult>, Array<TResult>>("map", cb);
        }
        /// <summary>
        /// Returns a new array containing all elements of the calling array for which the provided filtering function returns true.
        /// </summary>
        /// <param name="filter"></param>
        /// <returns></returns>
        public Array<TArrayItem> Filter(Func<TArrayItem, bool> filter)
        {
            using var cb = Callback.Create(filter);
            return JSRef!.Call<FuncCallback<TArrayItem, bool>, Array<TArrayItem>>("filter", cb);
        }
        /// <summary>
        /// Extracts a section of the calling array and returns a new array.
        /// </summary>
        /// <returns>A new array containing the extracted elements.</returns>
        public override Array<TArrayItem> Slice() => JSRef!.Call<Array<TArrayItem>>("slice");
        /// <summary>
        /// Extracts a section of the calling array and returns a new array.
        /// </summary>
        /// <param name="start">
        /// Zero-based index at which to start extraction, converted to an integer.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= start &lt; 0, start + array.length is used.<br/>
        /// - If start &lt; -array.length or start is omitted, 0 is used.<br/>
        /// - If start &gt;= array.length, nothing is extracted.
        /// </param>
        /// <returns>A new array containing the extracted elements.</returns>
        public override Array<TArrayItem> Slice(int start) => JSRef!.Call<int, Array<TArrayItem>>("slice", start);
        /// <summary>
        /// Extracts a section of the calling array and returns a new array.
        /// </summary>
        /// <param name="start">
        /// Zero-based index at which to start extraction, converted to an integer.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= start &lt; 0, start + array.length is used.<br/>
        /// - If start &lt; -array.length or start is omitted, 0 is used.<br/>
        /// - If start &gt;= array.length, nothing is extracted.
        /// </param>
        /// <param name="end">
        /// Zero-based index at which to end extraction, converted to an integer. slice() extracts up to but not including end.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= end &lt; 0, end + array.length is used.<br/>
        /// - If end &lt; -array.length, 0 is used.<br/>
        /// - If end &gt;= array.length or end is omitted, array.length is used, causing all elements until the end to be extracted.<br/>
        /// - If end implies a position before or at the position that start implies, nothing is extracted.<br/>
        /// </param>
        /// <returns>A new array containing the extracted elements.</returns>
        public override Array<TArrayItem> Slice(int start, int end) => JSRef!.Call<int, int, Array<TArrayItem>>("slice", start, end);
        /// <summary>
        /// Adds and/or removes elements from an array.
        /// </summary>
        /// <param name="start">
        /// Zero-based index at which to start changing the array, converted to an integer.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= start &lt; 0, start + array.length is used.<br/>
        /// - If start &lt; -array.length, 0 is used.<br/>
        /// - If start &gt;= array.length, no element will be deleted, but the method will behave as an adding function, adding as many elements as provided.<br/>
        /// - If start is omitted (and splice() is called with no arguments), nothing is deleted. This is different from passing undefined, which is converted to 0.<br/>
        /// </param>
        /// <returns></returns>
        public override Array<TArrayItem> Splice(int start) => JSRef!.Call<int, Array<TArrayItem>>("splice", start);
        /// <summary>
        /// Adds and/or removes elements from an array.
        /// </summary>
        /// <param name="start">
        /// Zero-based index at which to start changing the array, converted to an integer.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= start &lt; 0, start + array.length is used.<br/>
        /// - If start &lt; -array.length, 0 is used.<br/>
        /// - If start &gt;= array.length, no element will be deleted, but the method will behave as an adding function, adding as many elements as provided.<br/>
        /// - If start is omitted (and splice() is called with no arguments), nothing is deleted. This is different from passing undefined, which is converted to 0.<br/>
        /// </param>
        /// <param name="deleteCount">
        /// An integer indicating the number of elements in the array to remove from start.<rb />
        /// - If deleteCount is omitted, or if its value is greater than or equal to the number of elements after the position specified by start, then all the elements from start to the end of the array will be deleted. However, if you wish to pass any itemN parameter, you should pass Infinity as deleteCount to delete all elements after start, because an explicit undefined gets converted to 0.<br/>
        /// - If deleteCount is 0 or negative, no elements are removed. In this case, you should specify at least one new element (see below).
        /// </param>
        /// <returns></returns>
        public override Array<TArrayItem> Splice(int start, int deleteCount) => JSRef!.Call<int, int, Array<TArrayItem>>("splice", start, deleteCount);
        /// <summary>
        /// Adds and/or removes elements from an array.
        /// </summary>
        /// <param name="start">
        /// Zero-based index at which to start changing the array, converted to an integer.<br/>
        /// - Negative index counts back from the end of the array — if -array.length &lt;= start &lt; 0, start + array.length is used.<br/>
        /// - If start &lt; -array.length, 0 is used.<br/>
        /// - If start &gt;= array.length, no element will be deleted, but the method will behave as an adding function, adding as many elements as provided.<br/>
        /// - If start is omitted (and splice() is called with no arguments), nothing is deleted. This is different from passing undefined, which is converted to 0.<br/>
        /// </param>
        /// <param name="deleteCount">
        /// An integer indicating the number of elements in the array to remove from start.<rb />
        /// - If deleteCount is omitted, or if its value is greater than or equal to the number of elements after the position specified by start, then all the elements from start to the end of the array will be deleted. However, if you wish to pass any itemN parameter, you should pass Infinity as deleteCount to delete all elements after start, because an explicit undefined gets converted to 0.<br/>
        /// - If deleteCount is 0 or negative, no elements are removed. In this case, you should specify at least one new element (see below).
        /// </param>
        /// <param name="addItems">The elements to add to the array, beginning from start. If you do not specify any elements, splice() will only remove elements from the array.</param>
        /// <returns></returns>
        public Array<TArrayItem> Splice(int start, int deleteCount, TArrayItem[] addItems) => JSRef!.CallApply<Array<TArrayItem>>("splice", new object[] { start, deleteCount }.Concat(addItems.Select(o => (object?)o)).ToArray());
        /// <summary>
        /// Calls a function for each element in the calling array.
        /// </summary>
        /// <param name="fn"></param>
        public void ForEach(Action<TArrayItem> fn)
        {
            using var cb = Callback.Create(fn);
            JSRef!.CallVoid("forEach", cb);
        }
        /// <summary>
        /// Sorts the elements of an array in place and returns the reference to the same array, now sorted. The default sort order is ascending, built upon converting the elements into strings, then comparing their sequences of UTF-16 code units values.
        /// </summary>
        /// <param name="compareFn">
        /// A function that determines the order of the elements. The function is called with the following arguments:<br/>
        /// a - The first element for comparison.<br/>
        /// b - The second element for comparison.<br/>
        /// It should return a number where:<br/>
        /// - A negative value indicates that a should come before b.<br/>
        /// - A positive value indicates that a should come after b.<br/>
        /// - Zero or NaN indicates that a and b are considered equal.<br/>
        /// To memorize this, remember that (a, b) => a - b sorts numbers in ascending order.<br/>
        /// If omitted, the array elements are converted to strings, then sorted according to each character's Unicode code point value.
        /// </param>
        /// <returns>This Array instance</returns>
        public Array<TArrayItem> Sort(Func<TArrayItem, TArrayItem, int> compareFn)
        {
            using var cb = Callback.Create(compareFn);
            JSRef!.CallVoid("sort", cb);
            return this;
        }
    }
}
