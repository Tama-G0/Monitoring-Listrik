using System.Globalization;
using PantauListrik;

int failed = 0;
void Near(string name, double got, double want, double tol = 1e-6) { bool ok = Math.Abs(got - want) <= tol; if (!ok) failed++; Console.WriteLine($"{(ok ? "OK  " : "GAGAL")} {name}: {got} (harap {want})"); }
void True(string name, bool ok) { if (!ok) failed++; Console.WriteLine($"{(ok ? "OK  " : "GAGAL")} {name}"); }

var s = new Settings { OtherWatts = 35, PsuEfficiencyPercent = 80, MonitorWatts = 25 };
var now = new DateTime(2026, 12, 25, 10, 0, 0);
var r = new Reading(0.5, 40, "c", 25, true, 0.5, "g", null, true);
Near("total desktop (40+25+35)/0,8+25", PowerModel.Compute(r, s, now).TotalWatts, 150);
Near("monitor mati", PowerModel.Compute(r with { DisplayOn = false }, s, now).TotalWatts, 125);
Near("rincian = total", PowerModel.Compute(r, s, now).Parts.Sum(p => p.Watts), 150);
Near("baterai = daya sebenarnya + monitor", PowerModel.Compute(r with { BatteryDischargeWatts = 90 }, s, now).TotalWatts, 115);
Near("baterai lebih kecil dari CPU+GPU", PowerModel.Compute(r with { BatteryDischargeWatts = 30 }, s, now).Parts.Sum(p => p.Watts), 55);
var est = PowerModel.Compute(r with { CpuWatts = null, CpuLoad = 1 }, s, now);
Near("estimasi CPU beban penuh = TDP", est.Parts[0].Watts, 65); True("ditandai estimasi", !est.CpuMeasured && est.Parts[0].Source == Source.Estimate);

foreach (var (full, want) in new[] {
    ("12th Gen Intel(R) Core(TM) i5-12400", "i5-12400"), ("Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", "i7-9700K"), ("Intel(R) Core(TM) Ultra 7 265K", "Core Ultra 7 265K"),
    ("AMD Ryzen 5 5600X 6-Core Processor", "Ryzen 5 5600X"), ("AMD Ryzen 7 5700G with Radeon Graphics", "Ryzen 7 5700G"),
    ("NVIDIA GeForce RTX 3060 Ti", "RTX 3060 Ti"), ("AMD Radeon RX 6600 XT", "Radeon RX 6600 XT"), ("CPU", "CPU") })
    True($"nama {full} = {HardwareName.Short(full)}", HardwareName.Short(full) == want);

Near("tarif 1300 VA", new Settings().PricePerKwh, 1444.70);
Near("tarif sendiri + pajak", new Settings { TariffId = "custom", CustomTariff = 1000, TaxPercent = 10 }.PricePerKwh, 1100);

var dir = Directory.CreateTempSubdirectory().FullName; var path = Path.Combine(dir, "sub", "riwayat.csv");
var st = new EnergyStore(path);
for (int i = 0; i < 1800; i++) st.Add(now, 200, 2, 1500);
var u = st.Sum(now.Date, now.Date.AddDays(1));
Near("200 W selama 1 jam = 0,2 kWh", u.Kwh, 0.2, 1e-9); Near("biaya", u.Cost, 300, 1e-6);
st.Add(now, 200, 3600, 1500); Near("jeda tidur diabaikan", st.Sum(now.Date, now.Date.AddDays(1)).Kwh, 0.2, 1e-9);
True("belum cukup data untuk perkiraan", st.ProjectMonth(now.AddDays(1)) is null);
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("id-ID");
st.Save(); File.AppendAllText(path, "rusak,x\n");
Near("simpan & muat ulang (id-ID)", new EnergyStore(path).Sum(now.Date, now.Date.AddDays(1)).Kwh, 0.2, 1e-6);
var pr = new EnergyStore(null);
for (int d = 0; d < 4; d++) for (int i = 0; i < 240; i++) pr.Add(now.AddDays(d), 1000, 15, 1000); // 1 kWh/hari
Near("perkiraan sebulan 31 x 1 kWh", pr.ProjectMonth(now.AddDays(3))!.Value.Kwh, 31, 1e-6);
True("ekspor koma desimal", st.ExportCsv(CultureInfo.CurrentCulture).Contains(";0,2000;300,00;60"));
var load = PowerModel.Compute(r with { CpuWatts = 65 * 0.12 + 40, GpuWatts = 75 * 0.08 + 80 }, s, now);
var split = Attribution.Split(load, s, [new("Game", 30, 90), new("Chrome", 10, 10)]);
Near("bagian game (30/40 CPU + 90% GPU) / 0,8", split["Game"], (30 + 72) / 0.8, 1e-9);
Near("bagian Chrome", split["Chrome"], (10 + 8) / 0.8, 1e-9);
True("jumlah aplikasi di bawah total", split.Values.Sum() < load.TotalWatts);
True("PC menganggur tidak dibebankan ke aplikasi", Attribution.Split(PowerModel.Compute(r with { CpuWatts = 5, GpuWatts = 5 }, s, now), s, [new("Chrome", 1, 1)]).Count == 0);
var appPath = Path.Combine(dir, "aplikasi.csv"); var ap = new AppStore(appPath);
for (int i = 0; i < 240; i++) ap.Add(now, new Dictionary<string, double> { ["Game, Edisi 2"] = 100, ["Kecil"] = 0.1 }, 15, 1500);
ap.Add(now, new Dictionary<string, double> { ["Game, Edisi 2"] = 100 }, 3600, 1500);
ap.Save(now); var back = new AppStore(appPath).Top(now.Date, now.Date.AddDays(1));
True("nama dengan koma aman disimpan", back.Count == 2 && back[0].App == "Game  Edisi 2"); Near("0,1 kWh per aplikasi", back[0].Use.Kwh, 0.1, 1e-6); Near("biaya aplikasi", back[0].Use.Cost, 150, 1e-3);
ap.Save(now.AddDays(1)); True("aplikasi kecil digabung setelah hari lewat", new AppStore(appPath).Top(now.Date, now.Date.AddDays(1)).Any(a => a.App == AppStore.Others));
var (pf, pt) = PeriodRange.Of(Period.Week, now.Date); Near("7 hari", (pt - pf).Days, 7);
File.WriteAllText(Path.Combine(dir, "s.json"), "{rusak"); True("setelan rusak kembali ke bawaan", Settings.Load(Path.Combine(dir, "s.json"), false).TariffId == "r1300");
Directory.Delete(dir, true);
Console.WriteLine(failed == 0 ? "SEMUA LULUS" : $"{failed} GAGAL");
return failed;
