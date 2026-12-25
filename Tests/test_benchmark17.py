from pathlib import Path
import runpy
import tempfile
import unittest

root = Path(__file__).resolve().parents[1]
profile = runpy.run_path(str(root / "Tools/benchmark17.py"))["profile"]


class BenchmarkGuard(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.support = Path(directory.name)

    def test_no_steam_before_any_file_operations(self):
        with self.assertRaisesRegex(SystemExit, "Steam"):
            profile(self.support, False)
        self.assertEqual(list(self.support.iterdir()), [])

    def test_busy_runner(self):
        queue = self.support / "RimMods/bench/queue"
        queue.mkdir(parents=True)
        (queue / "pending.json").touch()
        with self.assertRaisesRegex(SystemExit, "busy"):
            profile(self.support, True)

    def test_checks_dll_and_keeps_settings_local_to_benchmark(self):
        folder = self.support / "RimWorld/Config"
        folder.mkdir(parents=True)
        (folder / "ModsConfig.xml").write_text(
            "<ModsConfigData><version>1.7.5041</version><activeMods>"
            "<li>aruclya.rimworldloadingoptimizer</li></activeMods></ModsConfigData>")
        with self.assertRaisesRegex(SystemExit, "DLL"):
            profile(self.support, True)
        dll = Path("1.7/Assemblies/RimWorldLoadingOptimizer.dll")
        copy = self.support / "Steam/steamapps/workshop/content/294100/3817423183" / dll
        copy.parent.mkdir(parents=True)
        copy.write_bytes((root / dll).read_bytes())
        settings = folder / "Mod_3817423183_RLOMod.xml"
        original = "<SettingsBlock><ModSettings><startupReport>False</startupReport></ModSettings></SettingsBlock>"
        settings.write_text(original)
        args = profile(self.support, True)
        self.assertEqual(args["cache"], "warm")
        self.assertIn("<startupReport>True", args["settings_files"][settings.name])
        self.assertEqual(original, settings.read_text())


if __name__ == "__main__":
    unittest.main()
