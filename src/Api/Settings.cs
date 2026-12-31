using System;
using System.Collections.Generic;

namespace SimpleTools
{
    /// <summary>A stored value that also describes how to show itself on a settings page.</summary>
    public abstract class Setting
    {
        protected Setting(string key, string label, string description)
        {
            Key = key;
            Label = label;
            Description = description;
        }

        public string Key { get; private set; }
        public string Label { get; private set; }
        public string Description { get; private set; }

        /// <summary>Raised after the value changed, from code or from the settings window.</summary>
        public event EventHandler Changed;

        internal abstract object Raw { get; set; }

        protected void OnChanged()
        {
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    public abstract class Setting<T> : Setting
    {
        T value;

        protected Setting(string key, string label, string description, T defaultValue)
            : base(key, label, description)
        {
            value = defaultValue;
        }

        public T Value
        {
            get { return value; }
            set
            {
                if (!IsValid(value) || Equals(this.value, value)) return;
                this.value = value;
                OnChanged();
            }
        }

        /// <summary>Invalid values, such as from a hand-edited file, are ignored.</summary>
        protected virtual bool IsValid(T candidate) { return candidate != null; }

        internal override object Raw
        {
            get { return value; }
            set { if (value is T) Value = (T)value; }
        }
    }

    public sealed class BoolSetting : Setting<bool>
    {
        public BoolSetting(string key, string label, string description, bool defaultValue)
            : base(key, label, description, defaultValue) { }
    }

    public sealed class NumberSetting : Setting<int>
    {
        public NumberSetting(string key, string label, string description, int defaultValue, int min, int max)
            : base(key, label, description, defaultValue)
        {
            Min = min;
            Max = max;
        }

        public int Min { get; private set; }
        public int Max { get; private set; }
        protected override bool IsValid(int candidate) { return candidate >= Min && candidate <= Max; }
    }

    public sealed class TextSetting : Setting<string>
    {
        public TextSetting(string key, string label, string description, string defaultValue)
            : base(key, label, description, defaultValue) { }
    }

    public sealed class ChoiceSetting : Setting<string>
    {
        /// <param name="options">Stored value and displayed text of each option.</param>
        public ChoiceSetting(string key, string label, string description, string defaultValue,
                             IEnumerable<KeyValuePair<string, string>> options)
            : base(key, label, description, defaultValue)
        {
            Options = new List<KeyValuePair<string, string>>(options).AsReadOnly();
        }

        public IList<KeyValuePair<string, string>> Options { get; private set; }

        protected override bool IsValid(string candidate)
        {
            foreach (var option in Options) if (option.Key == candidate) return true;
            return false;
        }
    }
}
