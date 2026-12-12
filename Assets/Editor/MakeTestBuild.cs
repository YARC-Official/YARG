using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Editor
{
    public static class MakeTestBuild
    {
        private const string YARG_DEV_BUILD = "YARG_DEV_BUILD";
        private const string YARG_TEST_BUILD = "YARG_TEST_BUILD";
        private const string YARG_NIGHTLY_BUILD = "YARG_NIGHTLY_BUILD";

        [MenuItem("File/Make Dev Build", false, 220)]
        public static void MakeDevBuildClicked()
        {
            MakeBuild(YARG_DEV_BUILD);
        }

        [MenuItem("File/Make Testing Build", false, 221)]
        public static void MakeTestingBuildClicked()
        {
            MakeBuild(YARG_TEST_BUILD);
        }

        [MenuItem("File/Make Nightly Build", false, 222)]
        public static void MakeNightlyBuildClicked()
        {
            MakeBuild(YARG_NIGHTLY_BUILD);
        }

        public static void MakeBuild(string defineSymbol)
        {
            // Get build settings
            var buildSettings = BuildPlayerWindow.DefaultBuildMethods.GetBuildPlayerOptions(default);

            // Get current defines
            // TODO: BuildTargetGroup is slated for deprecation, figure out how to do this with NamedBuildTarget instead
            var namedBuildTarget = UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            PlayerSettings.GetScriptingDefineSymbols(namedBuildTarget, out var originalDefines);
            originalDefines ??= Array.Empty<string>();

            // Set test build define
            var buildDefines = buildSettings.extraScriptingDefines ?? Array.Empty<string>();
            if (!originalDefines.Contains(defineSymbol) && !buildDefines.Contains(defineSymbol))
            {
                ArrayUtility.Add(ref buildDefines, defineSymbol);
            }

            buildSettings.extraScriptingDefines = buildDefines;

            // Build the player
            BuildPipeline.BuildPlayer(buildSettings);
        }

        // Builds for the command line, for the target picked with -buildTarget, e.g.
        //   Unity -batchmode -quit -projectPath . -buildTarget Linux64 -executeMethod Editor.MakeTestBuild.CommandLineDevBuild
        // The build goes to Builds/<type>-<target>/, or to the path given after -buildOutput.
        public static void CommandLineDevBuild()
        {
            MakeCommandLineBuild(YARG_DEV_BUILD, "Dev", BuildOptions.Development);
        }

        public static void CommandLineTestingBuild()
        {
            MakeCommandLineBuild(YARG_TEST_BUILD, "Testing", BuildOptions.None);
        }

        public static void CommandLineNightlyBuild()
        {
            MakeCommandLineBuild(YARG_NIGHTLY_BUILD, "Nightly", BuildOptions.None);
        }

        private static void MakeCommandLineBuild(string defineSymbol, string typeName, BuildOptions options)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            var executable = target switch
            {
                BuildTarget.StandaloneWindows or BuildTarget.StandaloneWindows64 => "YARG.exe",
                BuildTarget.StandaloneOSX => "YARG.app",
                _ => "YARG",
            };

            var location = GetCommandLineValue("-buildOutput") ??
                Path.Combine("Builds", $"{typeName}-{target}", executable);

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = location,
                target = target,
                options = options,
                extraScriptingDefines = new[] { defineSymbol },
            });

            Console.WriteLine($"Build result: {report.summary.result}, errors: {report.summary.totalErrors}, " +
                $"output: {location}");
            if (report.summary.result != BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
            }
        }

        private static string GetCommandLineValue(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}