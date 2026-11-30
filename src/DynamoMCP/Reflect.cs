using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace DynamoMCP
{
    /// <summary>
    /// Late-bound access to Dynamo members whose names or signatures differ between Dynamo 2.0 and 3.x.
    /// Every read returns null instead of throwing, so a member missing in one version only drops a field.
    /// </summary>
    internal static class R
    {
        private const BindingFlags Inst = BindingFlags.Public | BindingFlags.Instance;

        private static PropertyInfo Prop(Type t, string name)
        {
            try
            {
                return t.GetProperty(name, Inst);
            }
            catch (AmbiguousMatchException)
            {
                // A derived class hides the property with `new`; take the most derived one.
                return t.GetProperties(Inst).Where(p => p.Name == name).OrderByDescending(p => Depth(p.DeclaringType)).FirstOrDefault();
            }
        }

        private static int Depth(Type t)
        {
            int d = 0;
            while (t != null) { d++; t = t.BaseType; }
            return d;
        }

        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

        public static object Get(object o, string name)
        {
            if (o == null) return null;
            var p = Prop(o.GetType(), name);
            if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
            {
                try { return p.GetValue(o, null); }
                catch { return null; }
            }
            // Members Dynamo made internal in later versions (e.g. DynamoModel.SearchModel in 3.x), and public fields.
            return Hidden_(o, name);
        }

        private static object Hidden_(object o, string name)
        {
            try
            {
                for (var t = o.GetType(); t != null; t = t.BaseType)
                {
                    var hp = t.GetProperty(name, Hidden | BindingFlags.DeclaredOnly);
                    if (hp != null && hp.GetIndexParameters().Length == 0 && hp.GetGetMethod(true) != null) return hp.GetValue(o, null);
                    var f = t.GetField(name, Inst | Hidden | BindingFlags.DeclaredOnly);
                    if (f != null) return f.GetValue(o);
                }
            }
            catch { }
            return null;
        }

        public static string Str(object o, string name)
        {
            object v = Get(o, name);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool HasProp(object o, string name)
        {
            return o != null && Prop(o.GetType(), name) != null;
        }

        /// <summary>Set a property, converting strings to enums and numbers as needed.</summary>
        public static bool Set(object o, string name, object value)
        {
            if (o == null) return false;
            var p = Prop(o.GetType(), name);
            if (p == null || !p.CanWrite) return false;
            object converted;
            if (!TryConvert(value, p.PropertyType, out converted)) return false;
            try { p.SetValue(o, converted, null); return true; }
            catch { return false; }
        }

        /// <summary>Call the first public instance method with this name whose parameters accept the arguments.</summary>
        public static object Call(object o, string name, params object[] args)
        {
            if (o == null) return null;
            object result;
            if (TryCall(o, name, out result, args)) return result;
            return null;
        }

        public static bool TryCall(object o, string name, out object result, params object[] args)
        {
            result = null;
            if (o == null) return false;
            args = args ?? new object[0];
            foreach (var m in o.GetType().GetMethods(Inst).Where(x => x.Name == name && !x.IsGenericMethodDefinition))
            {
                var ps = m.GetParameters();
                if (ps.Length < args.Length) continue;
                var call = new object[ps.Length];
                bool ok = true;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i < args.Length)
                    {
                        if (!TryConvert(args[i], ps[i].ParameterType, out call[i])) { ok = false; break; }
                    }
                    else if (ps[i].IsOptional)
                    {
                        call[i] = ps[i].DefaultValue == DBNull.Value ? null : ps[i].DefaultValue;
                    }
                    else { ok = false; break; }
                }
                if (!ok) continue;
                try
                {
                    result = m.Invoke(o, call);
                    return true;
                }
                catch (TargetInvocationException e)
                {
                    throw e.InnerException ?? e;
                }
            }
            return false;
        }

        /// <summary>Construct a type with the first public constructor that accepts the arguments (exact matches first).</summary>
        public static object New(Type t, params object[] args)
        {
            var ctors = t.GetConstructors().Where(c => c.GetParameters().Length == args.Length).ToList();
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var c in ctors)
                {
                    var ps = c.GetParameters();
                    var call = new object[ps.Length];
                    bool ok = true;
                    for (int i = 0; i < ps.Length && ok; i++)
                    {
                        if (pass == 0)
                        {
                            if (args[i] == null ? ps[i].ParameterType.IsValueType : !ps[i].ParameterType.IsInstanceOfType(args[i])) ok = false;
                            else call[i] = args[i];
                        }
                        else ok = TryConvert(args[i], ps[i].ParameterType, out call[i]);
                    }
                    if (!ok) continue;
                    try { return c.Invoke(call); }
                    catch (TargetInvocationException e) { throw e.InnerException ?? e; }
                }
            }
            return null;
        }

        public static bool TryConvert(object a, Type t, out object r)
        {
            r = null;
            if (a == null) return !t.IsValueType || Nullable.GetUnderlyingType(t) != null;
            var under = Nullable.GetUnderlyingType(t) ?? t;
            if (under.IsInstanceOfType(a)) { r = a; return true; }
            try
            {
                if (under.IsEnum)
                {
                    if (a is string s) { r = Enum.Parse(under, s, true); return true; }
                    if (a is int || a is long) { r = Enum.ToObject(under, Convert.ToInt64(a)); return true; }
                    return false;
                }
                if (under == typeof(string)) { r = Convert.ToString(a, CultureInfo.InvariantCulture); return true; }
                if (under == typeof(Guid))
                {
                    Guid g;
                    if (a is string gs && Guid.TryParse(gs, out g)) { r = g; return true; }
                    return false;
                }
                if (under == typeof(bool))
                {
                    if (a is string bs) { bool b; if (bool.TryParse(bs, out b)) { r = b; return true; } return false; }
                    return false;
                }
                if (under.IsPrimitive || under == typeof(decimal))
                {
                    if (a is bool || under == typeof(char)) return false;
                    if (a is string ns)
                    {
                        double dv;
                        if (!double.TryParse(ns, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) return false;
                        r = Convert.ChangeType(dv, under, CultureInfo.InvariantCulture);
                        return true;
                    }
                    if (a is IConvertible)
                    {
                        r = Convert.ChangeType(a, under, CultureInfo.InvariantCulture);
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        public static IEnumerable Seq(object o)
        {
            return o as IEnumerable ?? new object[0];
        }
    }
}
