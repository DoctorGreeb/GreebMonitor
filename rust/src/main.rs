#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use directories::ProjectDirs;
use eframe::{egui, App, Frame, NativeOptions};
use nvml_wrapper::{enum_wrappers::device::TemperatureSensor, Nvml};
use serde::{Deserialize, Serialize};
use std::{fs, time::{Duration, Instant}};
use sysinfo::System;

#[derive(Clone, Serialize, Deserialize)]
struct Settings {
    show_cpu: bool,
    show_ram: bool,
    show_gpu: bool,
    show_gpu_temp: bool,
    show_fps: bool,
    show_core_graphs: bool,
    show_settings: bool,
    opacity: f32,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            show_cpu: true, show_ram: true, show_gpu: true, show_gpu_temp: true,
            show_fps: true, show_core_graphs: true, show_settings: false, opacity: 0.90,
        }
    }
}
impl Settings {
    fn path() -> Option<std::path::PathBuf> {
        ProjectDirs::from("com", "Greeb", "GreebMonitor").map(|p| p.config_dir().join("settings.json"))
    }
    fn load() -> Self {
        Self::path().and_then(|p| fs::read_to_string(p).ok())
            .and_then(|s| serde_json::from_str(&s).ok()).unwrap_or_default()
    }
    fn save(&self) {
        if let Some(path) = Self::path() {
            if let Some(dir) = path.parent() { let _ = fs::create_dir_all(dir); }
            if let Ok(data) = serde_json::to_vec_pretty(self) { let _ = fs::write(path, data); }
        }
    }
}

#[derive(Default)]
struct Telemetry {
    cpu: f32,
    ram_used_gb: f64,
    ram_total_gb: f64,
    gpu: Option<u32>,
    gpu_temp: Option<u32>,
    gpu_mem_used: Option<u64>,
    gpu_mem_total: Option<u64>,
    fps: Option<u32>,
    gpu_name: String,
}
struct GreebMonitor {
    settings: Settings,
    system: System,
    nvml: Option<Nvml>,
    telemetry: Telemetry,
    core_history: Vec<Vec<f32>>,
    last_sample: Instant,
}
impl GreebMonitor {
    fn new(cc: &eframe::CreationContext<'_>) -> Self {
        let mut style = (*cc.egui_ctx.style()).clone();
        style.visuals = egui::Visuals::dark();
        style.visuals.panel_fill = egui::Color32::from_rgba_unmultiplied(19, 23, 31, 245);
        style.visuals.window_fill = egui::Color32::from_rgb(25, 30, 40);
        style.spacing.item_spacing = egui::vec2(12.0, 10.0);
        cc.egui_ctx.set_style(style);
        let mut system = System::new();
        system.refresh_cpu_usage();
        system.refresh_memory();
        let core_count = system.cpus().len();
        Self {
            settings: Settings::load(), system, nvml: Nvml::init().ok(),
            telemetry: Telemetry::default(),
            core_history: vec![Vec::with_capacity(80); core_count],
            last_sample: Instant::now() - Duration::from_secs(2),
        }
    }
    fn sample(&mut self) {
        self.system.refresh_cpu_usage();
        self.system.refresh_memory();
        self.telemetry.cpu = self.system.global_cpu_usage();
        self.telemetry.ram_total_gb = self.system.total_memory() as f64 / 1_073_741_824.0;
        self.telemetry.ram_used_gb = (self.system.total_memory() - self.system.available_memory()) as f64 / 1_073_741_824.0;
        let cpus = self.system.cpus();
        if self.core_history.len() != cpus.len() {
            self.core_history = vec![Vec::with_capacity(80); cpus.len()];
        }
        for (history, cpu) in self.core_history.iter_mut().zip(cpus.iter()) {
            history.push(cpu.cpu_usage().clamp(0.0, 100.0));
            if history.len() > 80 { history.remove(0); }
        }
        if let Some(nvml) = &self.nvml {
            if let Ok(device) = nvml.device_by_index(0) {
                self.telemetry.gpu_name = device.name().unwrap_or_else(|_| "NVIDIA GPU".into());
                self.telemetry.gpu = device.utilization_rates().ok().map(|u| u.gpu);
                self.telemetry.gpu_temp = device.temperature(TemperatureSensor::Gpu).ok();
                if let Ok(memory) = device.memory_info() {
                    self.telemetry.gpu_mem_used = Some(memory.used / 1_048_576);
                    self.telemetry.gpu_mem_total = Some(memory.total / 1_048_576);
                }
            }
        }
        self.last_sample = Instant::now();
    }
    fn metric(ui: &mut egui::Ui, name: &str, value: &str, color: egui::Color32, alpha: u8) {
        egui::Frame::group(ui.style())
            .fill(egui::Color32::from_rgba_unmultiplied(34, 40, 52, alpha))
            .inner_margin(egui::Margin::symmetric(16, 12)).corner_radius(10.0)
            .show(ui, |ui| {
                ui.label(egui::RichText::new(name).size(12.0).color(egui::Color32::from_rgb(160, 174, 195)));
                ui.label(egui::RichText::new(value).size(25.0).strong().color(color));
            });
    }
    fn core_graphs(&self, ui: &mut egui::Ui) {
        if self.core_history.is_empty() { return; }
        ui.add_space(6.0);
        ui.label(egui::RichText::new("ЗАГРУЗКА ЛОГИЧЕСКИХ ЯДЕР").size(11.0)
            .color(egui::Color32::from_rgb(160, 174, 195)));
        let columns = 6usize;
        egui::Grid::new("cpu_core_graphs").num_columns(columns).spacing([8.0, 8.0])
            .show(ui, |ui| {
                for (index, history) in self.core_history.iter().enumerate() {
                    ui.vertical(|ui| {
                        let current = history.last().copied().unwrap_or(0.0);
                        ui.horizontal(|ui| {
                            ui.label(egui::RichText::new(format!("ЯДРО {}", index + 1)).size(10.0)
                                .color(egui::Color32::from_gray(170)));
                            ui.label(egui::RichText::new(format!("{current:.0}%")).size(10.0).strong());
                        });
                        let (rect, _) = ui.allocate_exact_size(egui::vec2(112.0, 34.0), egui::Sense::hover());
                        let painter = ui.painter_at(rect);
                        painter.rect_filled(rect, 4.0, egui::Color32::from_rgb(35, 42, 54));
                        if history.len() > 1 {
                            let points: Vec<egui::Pos2> = history.iter().enumerate().map(|(i, value)| {
                                let x = rect.left() + rect.width() * i as f32 / 79.0;
                                let y = rect.bottom() - rect.height() * value / 100.0;
                                egui::pos2(x, y)
                            }).collect();
                            painter.add(egui::Shape::line(points, egui::Stroke::new(1.7,
                                egui::Color32::from_rgb(91, 205, 150))));
                        }
                    });
                    if (index + 1) % columns == 0 { ui.end_row(); }
                }
            });
    }
}
impl App for GreebMonitor {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut Frame) {
        if self.last_sample.elapsed() >= Duration::from_millis(750) { self.sample(); }
        ctx.request_repaint_after(Duration::from_millis(150));
        let alpha = (self.settings.opacity.clamp(0.0, 1.0) * 255.0) as u8;
        egui::CentralPanel::default().frame(
            egui::Frame::new().fill(egui::Color32::from_rgba_unmultiplied(19, 23, 31, alpha))
                .inner_margin(egui::Margin::same(14))
        ).show(ctx, |ui| {
            ui.horizontal(|ui| {
                ui.heading(egui::RichText::new("GreebMonitor").size(21.0).strong());
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    if ui.button(if self.settings.show_settings { "Закрыть настройки" } else { "⚙ Настройки" }).clicked() {
                        self.settings.show_settings = !self.settings.show_settings;
                    }
                    if ui.button("↔ Переместить").clicked() {
                        ctx.send_viewport_cmd(egui::ViewportCommand::StartDrag);
                    }
                });
            });
            ui.add_space(8.0);
            if self.settings.show_settings {
                egui::Frame::group(ui.style()).fill(egui::Color32::from_rgb(29, 35, 46))
                    .inner_margin(16.0).corner_radius(12.0).show(ui, |ui| {
                        ui.heading("Показатели");
                        ui.checkbox(&mut self.settings.show_cpu, "CPU");
                        ui.checkbox(&mut self.settings.show_core_graphs, "Графики загрузки ядер CPU");
                        ui.checkbox(&mut self.settings.show_ram, "RAM");
                        ui.checkbox(&mut self.settings.show_gpu, "GPU");
                        ui.checkbox(&mut self.settings.show_gpu_temp, "Температура GPU");
                        ui.checkbox(&mut self.settings.show_fps, "FPS (ещё не подключён)");
                        ui.add(egui::Slider::new(&mut self.settings.opacity, 0.25..=1.0).text("Непрозрачность"));
                        if ui.button("Сохранить настройки").clicked() { self.settings.save(); }
                    });
            } else {
                ui.horizontal_wrapped(|ui| {
                    if self.settings.show_fps { Self::metric(ui, "FPS", "—", egui::Color32::WHITE, alpha); }
                    if self.settings.show_gpu {
                        let value = self.telemetry.gpu.map(|v| format!("{v}%")).unwrap_or_else(|| "—".into());
                        let memory = match (self.telemetry.gpu_mem_used, self.telemetry.gpu_mem_total) {
                            (Some(used), Some(total)) => format!("  VRAM {used}/{total} MB"),
                            _ => String::new(),
                        };
                        Self::metric(ui, "GPU LOAD", &(value + &memory), egui::Color32::from_rgb(101, 214, 255), alpha);
                    }
                    if self.settings.show_gpu_temp {
                        let value = self.telemetry.gpu_temp.map(|v| format!("{v} °C")).unwrap_or_else(|| "—".into());
                        Self::metric(ui, "GPU TEMP", &value, egui::Color32::from_rgb(255, 190, 100), alpha);
                    }
                    if self.settings.show_cpu {
                        Self::metric(ui, "CPU", &format!("{:.0}%", self.telemetry.cpu), egui::Color32::from_rgb(119, 227, 154), alpha);
                    }
                    if self.settings.show_ram {
                        Self::metric(ui, "RAM", &format!("{:.1}/{:.1} GB", self.telemetry.ram_used_gb, self.telemetry.ram_total_gb), egui::Color32::from_rgb(255, 209, 102), alpha);
                    }
                });
                if self.settings.show_core_graphs { self.core_graphs(ui); }
                ui.add_space(4.0);
                ui.label(egui::RichText::new(if self.telemetry.gpu_name.is_empty() { "Ожидание данных NVIDIA NVML" } else { &self.telemetry.gpu_name })
                    .small().color(egui::Color32::from_gray(145)));
            }
        });
    }
}
fn main() -> eframe::Result<()> {
    let options = NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size([920.0, 300.0])
            .with_min_inner_size([620.0, 180.0])
            .with_decorations(false)
            .with_always_on_top()
            .with_transparent(true),
        ..Default::default()
    };
    eframe::run_native("GreebMonitor", options, Box::new(|cc| Ok(Box::new(GreebMonitor::new(cc)))))
}
