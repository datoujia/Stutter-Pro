using System;
using System.IO;

namespace StutterPro
{
    static partial class EngineTest
    {
        // The launcher supplies an absolute path so an isolated build can live anywhere.
        // A normal dist build also works when run next to the verification directory.
        static string FixtureRoot
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("SP_VERIFY_FIXTURES");
                return Path.GetFullPath(string.IsNullOrEmpty(configured)
                    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "verification", "fixtures")
                    : configured);
            }
        }

        static string SampleChartPath { get { return Path.Combine(FixtureRoot, "sample_4k.osu"); } }
    }
}
