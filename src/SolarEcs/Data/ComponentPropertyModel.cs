using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SolarEcs.Data
{
    /// <summary>
    /// Describes a single flattened database column derived from a component property tree.
    /// For a component with a complex property Min of type Measurement{Value,UnitOfMeasure},
    /// two FlatProperties are produced: Min_Value (double?) and Min_UnitOfMeasure (Guid?).
    /// </summary>
    public class FlatProperty
    {
        /// <summary>The full column name (e.g. "Min_Value").</summary>
        public string ColumnName { get; }
        /// <summary>The leaf property type (e.g. double?).</summary>
        public Type PropertyType { get; }
        /// <summary>True if this is a complex container (non-leaf), false for leaf columns.</summary>
        public bool IsComplex { get; }
        /// <summary>Nested children if this is a complex property.</summary>
        public IReadOnlyList<FlatProperty> Children { get; }
        /// <summary>The PropertyInfo at this level.</summary>
        public PropertyInfo Property { get; }
        /// <summary>Parent FlatProperty, null for top-level.</summary>
        public FlatProperty Parent { get; internal set; }

        internal FlatProperty(string columnName, Type propertyType, PropertyInfo property, bool isComplex, List<FlatProperty> children)
        {
            ColumnName = columnName;
            PropertyType = propertyType;
            Property = property;
            IsComplex = isComplex;
            Children = children.AsReadOnly();
            foreach (var c in children) c.Parent = this;
        }

        /// <summary>
        /// Returns the sequence of PropertyInfo values from the component root to this leaf.
        /// E.g. [PropertyInfo("Min"), PropertyInfo("Value")] for a Min_Value column.
        /// Useful for reconstructing nested objects from flat column values.
        /// </summary>
        public IEnumerable<PropertyInfo> PropertyPath
        {
            get
            {
                var stack = new List<PropertyInfo>();
                var current = this;
                while (current != null)
                {
                    stack.Add(current.Property);
                    current = current.Parent;
                }
                stack.Reverse();
                return stack;
            }
        }

        public override string ToString() => ColumnName;
    }

    /// <summary>
    /// Provides flattened property metadata for component types, supporting complex
    /// (nested object) properties that must be serialised as Parent_Child columns.
    /// Backends (EF6, Sqlil, Memory) can use this model for schema generation,
    /// INSERT value extraction, and SELECT result materialisation.
    /// </summary>
    public static class ComponentPropertyModel
    {
        /// <summary>
        /// Returns true for types that can be stored as a single database column.
        /// Complex types (classes with readable/writable properties) should be
        /// flattened instead.
        /// </summary>
        public static bool IsSimpleType(Type type)
        {
            if (type == typeof(string)) return true;
            if (type == typeof(byte[])) return true;
            if (type.IsArray && type.GetArrayRank() == 1 && IsSimpleType(type.GetElementType()))
                return true;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return IsSimpleType(type.GetGenericArguments()[0]);
            return type.IsValueType && !type.IsGenericType;
        }

        /// <summary>
        /// Returns the flattened list of leaf-level column descriptors for a component type.
        /// Complex (non-simple) properties are recursively expanded using underscore naming.
        /// </summary>
        public static List<FlatProperty> GetFlattenedProperties(Type componentType)
        {
            var result = new List<FlatProperty>();
            var topLevel = componentType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead);
            foreach (var prop in topLevel)
            {
                CollectLeafProperties(prop, prop.Name, result);
            }
            return result;
        }

        private static FlatProperty CollectLeafProperties(PropertyInfo property, string prefix, List<FlatProperty> leaves)
        {
            var type = property.PropertyType;

            if (IsSimpleType(type))
            {
                var leaf = new FlatProperty(prefix, type, property, false, new List<FlatProperty>());
                leaves.Add(leaf);
                return leaf;
            }

            var children = new List<FlatProperty>();
            var nestedProps = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead);

            foreach (var nested in nestedProps)
            {
                var childPrefix = $"{prefix}_{nested.Name}";
                var child = CollectLeafProperties(nested, childPrefix, leaves);
                if (child != null) children.Add(child);
            }

            if (children.Count == 0) return null;

            var complex = new FlatProperty(prefix, type, property, true, children);
            return complex;
        }

        /// <summary>
        /// Reconstructs a component instance from a flat column-value lookup.
        /// </summary>
        public static TComponent CreateFromFlat<TComponent>(Func<string, object> columnValue)
            where TComponent : class
        {
            var properties = GetFlattenedProperties(typeof(TComponent));
            var component = (TComponent)Activator.CreateInstance(typeof(TComponent), nonPublic: true);

            var complexCache = new Dictionary<string, object>();

            foreach (var flat in properties)
            {
                var value = columnValue(flat.ColumnName);
                if (value == null || value == DBNull.Value) continue;

                // Walk the property path to set the value on the right nested object
                var path = flat.PropertyPath.ToArray();
                // path[0] is the top-level property on component
                // path[^1] is the leaf property

                object current = component;
                for (int i = 1; i < path.Length; i++)
                {
                    var parentProp = path[i - 1];
                    var childObj = parentProp.GetValue(current);
                    if (childObj == null)
                    {
                        childObj = Activator.CreateInstance(parentProp.PropertyType, nonPublic: true);
                        parentProp.SetValue(current, childObj);
                    }
                    current = childObj;
                }

                // Set the leaf value
                var leafProp = path[^1];
                var converted = ConvertValue(value, leafProp.PropertyType);
                leafProp.SetValue(current, converted);
            }

            return component;
        }

        /// <summary>
        /// Extracts flat column values from a component instance.
        /// </summary>
        public static Dictionary<string, object> ExtractFlatValues(object component)
        {
            var result = new Dictionary<string, object>();
            var properties = GetFlattenedProperties(component.GetType());

            foreach (var flat in properties)
            {
                var value = GetValueAtPath(component, flat.PropertyPath);
                result[flat.ColumnName] = value ?? DBNull.Value;
            }

            return result;
        }

        private static object GetValueAtPath(object root, IEnumerable<PropertyInfo> path)
        {
            object current = root;
            foreach (var prop in path)
            {
                if (current == null) return null;
                current = prop.GetValue(current);
            }
            return current;
        }

        private static object ConvertValue(object value, Type targetType)
        {
            if (value == null || value == DBNull.Value) return null;

            var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (value.GetType() == underlyingType) return value;

            if (underlyingType == typeof(Guid))
                return Guid.Parse(value.ToString());
            if (underlyingType == typeof(DateOnly))
                return DateOnly.Parse(value.ToString());
            if (underlyingType == typeof(DateTime))
            {
                var dt = Convert.ToDateTime(value);
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }

            return Convert.ChangeType(value, underlyingType);
        }
    }
}
