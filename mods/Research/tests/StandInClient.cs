using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ResearchTests
{
    /// <summary>
    /// Answers for an interface that only exists in the client: passes calls on to a real object where that has them,
    /// else gives what was set here, else another stand-in or an empty value.
    /// </summary>
    public class StandIn : DispatchProxy
    {
        object behind;
        readonly Dictionary<string, object> answers = new();
        public static readonly HashSet<string> Asked = new();

        public static object Make(Type type, object behind = null, Dictionary<string, object> answers = null)
        {
            object made = typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.GetGenericArguments().Length == 2).MakeGenericMethod(type, typeof(StandIn)).Invoke(null, null);
            var standIn = (StandIn)made;
            standIn.behind = behind;
            foreach (var (name, value) in answers ?? new()) standIn.answers[name] = value;
            return made;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (answers.TryGetValue(method.Name, out object value)) return value is System.Func<object[], object> run ? run(args) : value;
            if (behind != null && method.DeclaringType.IsInstanceOfType(behind)) return method.Invoke(behind, args);
            Asked.Add(method.DeclaringType.Name + "." + method.Name);

            Type type = method.ReturnType;
            if (type == typeof(void)) return null;
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (type.IsInterface) return answers[method.Name] = Make(type);
            if (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null && method.Name.StartsWith("get_")) return answers[method.Name] = Activator.CreateInstance(type);
            return null;
        }
    }
}
