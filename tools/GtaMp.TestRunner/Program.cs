using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Sdk;

namespace GtaMp.TestRunner
{
    /// <summary>
    /// Small reflection-based runner for the xUnit test assembly.
    ///
    /// VSTest on this Android/proot host cannot find the .NET muxer because /proc/self/exe
    /// points at the proot loader, so `dotnet test` aborts before running anything. This
    /// runner executes the same [Fact]/[Theory] methods directly. It is only a local
    /// convenience; GitHub Actions uses the normal `dotnet test` path on x64.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Assembly assembly = typeof(GtaMp.Tests.QuantizationTests).Assembly;
            Type[] testTypes = assembly.GetTypes()
                .Where(type => type.IsClass && !type.IsAbstract && type.Namespace == "GtaMp.Tests")
                .OrderBy(type => type.FullName, StringComparer.Ordinal)
                .ToArray();

            int passed = 0;
            int failed = 0;
            List<string> failures = new List<string>();

            foreach (Type type in testTypes)
            {
                MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(method => method.GetCustomAttributes(typeof(FactAttribute), true).Length > 0)
                    .OrderBy(method => method.Name, StringComparer.Ordinal)
                    .ToArray();

                if (methods.Length == 0)
                {
                    continue;
                }

                Console.WriteLine(type.FullName);

                foreach (MethodInfo method in methods)
                {
                    object instance;
                    try
                    {
                        instance = Activator.CreateInstance(type);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        failures.Add(type.FullName + "." + method.Name + ": could not create test class: " + ex);
                        continue;
                    }

                    TheoryAttribute theory = method.GetCustomAttribute<TheoryAttribute>();
                    if (theory != null)
                    {
                        InlineDataAttribute[] data = method.GetCustomAttributes<InlineDataAttribute>().ToArray();
                        if (data.Length == 0)
                        {
                            failed++;
                            failures.Add(type.FullName + "." + method.Name + ": no InlineData rows");
                            continue;
                        }

                        foreach (InlineDataAttribute row in data)
                        {
                            object[] values = row.GetData(method).First();
                            RunOne(instance, method, values, ref passed, ref failed, failures);
                        }
                    }
                    else
                    {
                        RunOne(instance, method, null, ref passed, ref failed, failures);
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("Passed: " + passed);
            Console.WriteLine("Failed: " + failed);

            if (failures.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("Failures:");
                foreach (string failure in failures)
                {
                    Console.WriteLine("  - " + failure);
                }

                return 1;
            }

            return 0;
        }

        private static void RunOne(
            object instance,
            MethodInfo method,
            object[] values,
            ref int passed,
            ref int failed,
            List<string> failures)
        {
            string name = method.DeclaringType.FullName + "." + method.Name;
            if (values != null)
            {
                name += "(" + string.Join(", ", values.Select(value => value == null ? "null" : value.ToString())) + ")";
            }

            try
            {
                method.Invoke(instance, values);
                passed++;
                Console.WriteLine("  PASS " + name);
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                Exception inner = ex.InnerException ?? ex;
                failures.Add(name + ": " + inner.GetType().Name + ": " + inner.Message);
                Console.WriteLine("  FAIL " + name + " -> " + inner.GetType().Name + ": " + inner.Message);
            }
            catch (Exception ex)
            {
                failed++;
                failures.Add(name + ": " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine("  FAIL " + name + " -> " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
