using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class ProcessRunner
    {
        public static void Run(ToolItem tool, bool force32 = false, bool force64 = false, bool asAdmin = false, bool bypassExecutionPolicy = true)
        {
            if (tool == null) return;

            string cmdToRun = tool.Command;

            // Selección inteligente para herramientas de arquitectura Dual
            if (tool.IsDualArchitecture && !string.IsNullOrWhiteSpace(tool.Command32))
            {
                if (force32)
                {
                    cmdToRun = tool.Command32;
                }
                else if (force64)
                {
                    cmdToRun = tool.Command;
                }
                else
                {
                    // Detección automática según la arquitectura del Windows actual
                    cmdToRun = Environment.Is64BitOperatingSystem ? tool.Command : tool.Command32;
                }
            }

            Run(cmdToRun, asAdmin, bypassExecutionPolicy);

            // Si la herramienta tiene archivo .txt de licencias/notas o carpeta complementaria (ej. Driver Booster, Kyocera),
            // abrirlos automáticamente y traerlos al frente en primer plano.
            CompanionService.LaunchCompanionsAndBringToFront(tool);
        }

        public static void Run(string command, bool asAdmin = false, bool bypassExecutionPolicy = true)
        {
            if (string.IsNullOrWhiteSpace(command)) return;

            string cmdTrim = command.Trim();
            string baseDir = PortableManager.BaseDirectory;
            string policyArg = bypassExecutionPolicy ? "-ExecutionPolicy Bypass " : "";

            // 1. One-liners de PowerShell (irm, iex, curl, wget)
            if (cmdTrim.StartsWith("irm ", StringComparison.OrdinalIgnoreCase) ||
                cmdTrim.StartsWith("iex ", StringComparison.OrdinalIgnoreCase) ||
                cmdTrim.StartsWith("curl ", StringComparison.OrdinalIgnoreCase) ||
                cmdTrim.StartsWith("wget ", StringComparison.OrdinalIgnoreCase) ||
                cmdTrim.Contains("| iex", StringComparison.OrdinalIgnoreCase) ||
                cmdTrim.Contains("|iex", StringComparison.OrdinalIgnoreCase))
            {
                string encodedCmd = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(cmdTrim));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoExit {policyArg}-EncodedCommand {encodedCmd}",
                    UseShellExecute = true,
                    WorkingDirectory = baseDir
                };
                if (asAdmin) psi.Verb = "runas";
                AppLogger.Info("ProcessRunner", $"Ejecutando comando web PowerShell (Admin={asAdmin}, Bypass={bypassExecutionPolicy})");
                Process.Start(psi);
                return;
            }

            // 2. Resolver ruta absoluta o relativa
            string targetPath = Path.IsPathRooted(cmdTrim) ? cmdTrim : Path.Combine(baseDir, cmdTrim);

            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                // Si la ruta configurada es una carpeta (en vez de un archivo directo)
                if (Directory.Exists(targetPath))
                {
                    string? exeInFolder = FindExecutableInFolder(targetPath);
                    if (exeInFolder != null && File.Exists(exeInFolder))
                    {
                        var exePsi = new ProcessStartInfo
                        {
                            FileName = exeInFolder,
                            UseShellExecute = true,
                            WorkingDirectory = Path.GetDirectoryName(exeInFolder) ?? targetPath
                        };
                        if (asAdmin) exePsi.Verb = "runas";
                        Process.Start(exePsi);
                        return;
                    }

                    // Si no contiene ningún ejecutable, abrir en Explorer
                    Process.Start("explorer.exe", $"\"{targetPath}\"");
                    return;
                }

                // Si es una imagen ISO o IMG, montar y ejecutar instalador automáticamente
                if (targetPath.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || targetPath.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
                {
                    RunIso(targetPath, openExplorerOnly: false, asAdmin: asAdmin);
                    return;
                }

                if (targetPath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoExit {policyArg}-File \"{targetPath}\"",
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(targetPath) ?? baseDir
                    };
                    if (asAdmin) psi.Verb = "runas";
                    AppLogger.Info("ProcessRunner", $"Ejecutando script .ps1 '{targetPath}' (Admin={asAdmin}, Bypass={bypassExecutionPolicy})");
                    Process.Start(psi);
                }
                else if (targetPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || targetPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c \"\"{targetPath}\"\"",
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(targetPath) ?? baseDir
                    };
                    if (asAdmin) psi.Verb = "runas";
                    Process.Start(psi);
                }
                else
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = targetPath,
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(targetPath) ?? baseDir
                    };
                    if (asAdmin) psi.Verb = "runas";
                    Process.Start(psi);
                }
                return;
            }

            // 3. Comando del sistema genérico (ej: sfc, cleanmgr, taskmgr, etc.)
            var cmdPsi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"NexusRunner\" {cmdTrim}",
                UseShellExecute = true,
                CreateNoWindow = true,
                WorkingDirectory = baseDir
            };
            if (asAdmin) cmdPsi.Verb = "runas";
            Process.Start(cmdPsi);
        }

        public static string? FindExecutableInFolder(string folderPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                    return null;

                // SEGURIDAD ESTRICTA: NUNCA buscar en la raíz de una unidad (F:\, C:\), en baseDir ni en la raíz de PortableApps
                string baseDir = PortableManager.BaseDirectory;
                string root = Path.GetPathRoot(folderPath) ?? "";
                if (folderPath.TrimEnd('\\', '/').Equals(root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                    folderPath.TrimEnd('\\', '/').Equals(baseDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                    folderPath.TrimEnd('\\', '/').Equals(ConfigService.PortableAppsDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string folderName = new DirectoryInfo(folderPath).Name;
                var exes = Directory.GetFiles(folderPath, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length == 0)
                {
                    exes = Directory.GetFiles(folderPath, "*.exe", SearchOption.AllDirectories);
                }

                if (exes.Length > 0)
                {
                    // Descartar desinstaladores y actualizadores automáticos
                    var candidates = exes.Where(e =>
                    {
                        string name = Path.GetFileName(e).ToLowerInvariant();
                        return !name.Contains("unins") && !name.Contains("setup") && !name.Contains("update");
                    }).ToList();

                    if (candidates.Count == 0) candidates = exes.ToList();

                    // Priorizar el ejecutable que tenga nombre más parecido a la carpeta
                    var match = candidates.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e).Equals(folderName, StringComparison.OrdinalIgnoreCase));
                    if (match != null) return match;

                    // O el ejecutable con mayor tamaño (generalmente el ejecutable principal)
                    return candidates.OrderByDescending(f => new FileInfo(f).Length).First();
                }

                // Scripts .bat, .cmd o .ps1 si no hay .exe
                var scripts = Directory.GetFiles(folderPath, "*.bat", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.GetFiles(folderPath, "*.cmd", SearchOption.TopDirectoryOnly))
                    .Concat(Directory.GetFiles(folderPath, "*.ps1", SearchOption.TopDirectoryOnly))
                    .ToArray();

                if (scripts.Length == 0)
                {
                    scripts = Directory.GetFiles(folderPath, "*.bat", SearchOption.AllDirectories)
                        .Concat(Directory.GetFiles(folderPath, "*.cmd", SearchOption.AllDirectories))
                        .Concat(Directory.GetFiles(folderPath, "*.ps1", SearchOption.AllDirectories))
                        .ToArray();
                }

                if (scripts.Length > 0)
                {
                    // Priorizar scripts que inicien la interfaz o contengan start/run/gui
                    var startScript = scripts.FirstOrDefault(s =>
                    {
                        string n = Path.GetFileNameWithoutExtension(s).ToLowerInvariant();
                        return n.StartsWith("start") || n.StartsWith("run") || n.Contains("gui") || n.Equals(folderName.ToLowerInvariant());
                    });

                    return startScript ?? scripts[0];
                }

                // Imágenes de disco .iso o .img dentro de la subcarpeta
                var diskImages = Directory.GetFiles(folderPath, "*.iso", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.GetFiles(folderPath, "*.img", SearchOption.TopDirectoryOnly))
                    .ToArray();
                if (diskImages.Length > 0)
                {
                    return diskImages[0];
                }
            }
            catch { }

            return null;
        }

        public static void OpenFileLocation(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return;
            string baseDir = PortableManager.BaseDirectory;
            string targetPath = Path.IsPathRooted(command) ? command : Path.Combine(baseDir, command);

            if (File.Exists(targetPath))
            {
                Process.Start("explorer.exe", $"/select,\"{targetPath}\"");
            }
            else
            {
                string? dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start("explorer.exe", $"\"{dir}\"");
                }
                else
                {
                    Process.Start("explorer.exe", $"\"{baseDir}\"");
                }
            }
        }

        /// <summary>
        /// Monta automáticamente una imagen ISO o IMG y ejecuta su instalador principal (setup.exe, install.exe, etc.).
        /// Si no contiene instalador directo o si openExplorerOnly es true, abre la unidad montada en el Explorador.
        /// Versión sincrónica / desatendida para compatibilidad con llamadas existentes.
        /// </summary>
        public static void RunIso(string isoPath, bool openExplorerOnly = false, bool asAdmin = false)
        {
            _ = RunIsoAsync(isoPath, openExplorerOnly, asAdmin);
        }

        /// <summary>
        /// Monta de forma asíncrona una imagen ISO o IMG, esperando la confirmación de que la unidad se montó
        /// y de que el instalador setup.exe (o el Explorador) inició exitosamente.
        /// Retorna (true, Mensaje) si arrancó o (false, Error) si ocurrió algún fallo en el proceso.
        /// </summary>
        public static async Task<(bool Success, string Message)> RunIsoAsync(string isoPath, bool openExplorerOnly = false, bool asAdmin = false)
        {
            if (string.IsNullOrWhiteSpace(isoPath))
                return (false, "Ruta de imagen ISO/IMG no especificada.");

            string baseDir = PortableManager.BaseDirectory;
            string fullIsoPath = Path.IsPathRooted(isoPath) ? isoPath : Path.Combine(baseDir, isoPath);

            if (!File.Exists(fullIsoPath))
            {
                Debug.WriteLine($"[ProcessRunner] Archivo ISO/IMG no encontrado: {fullIsoPath}");
                return (false, $"Archivo ISO/IMG no encontrado en '{fullIsoPath}'.");
            }

            return await Task.Run<(bool Success, string Message)>(async () =>
            {
                try
                {
                    string escapedPath = fullIsoPath.Replace("'", "''");
                    string openExpParam = openExplorerOnly ? "$true" : "$false";
                    string asAdminParam = asAdmin ? "$true" : "$false";

                    string script = $@"
$iso = '{escapedPath}';
$openOnly = {openExpParam};
$elevate = {asAdminParam};
try {{
    $img = Mount-DiskImage -ImagePath $iso -PassThru -ErrorAction SilentlyContinue;
    if (-not $img -or -not $img.Attached) {{
        $img = Get-DiskImage -ImagePath $iso -ErrorAction SilentlyContinue;
    }}
    if (-not $img -or -not $img.Attached) {{
        Write-Output ""ERROR:No se pudo asociar la imagen de disco en el sistema. Verifica permisos o integridad del archivo."";
        try {{ Start-Process 'explorer.exe' -ArgumentList ""`""$iso`""""; }} catch {{ }}
        return;
    }}
    $d = $null;
    for ($i = 0; $i -lt 15; $i++) {{
        $vol = $img | Get-Volume -ErrorAction SilentlyContinue;
        if ($vol) {{
            $valid = $vol | Where-Object {{ $_.DriveLetter }} | Select-Object -First 1;
            if ($valid -and $valid.DriveLetter) {{
                $d = $valid.DriveLetter;
                break;
            }}
        }}
        Start-Sleep -Milliseconds 400;
        $img = Get-DiskImage -ImagePath $iso -ErrorAction SilentlyContinue;
    }}
    if (-not $d) {{
        $cd = Get-CimInstance Win32_CDROMDrive -ErrorAction SilentlyContinue | Where-Object {{ $_.Drive -and (Test-Path ""$($_.Drive)\setup.exe"") }} | Select-Object -First 1;
        if ($cd) {{
            $d = $cd.Drive.TrimEnd(':');
        }}
    }}
    if ($d) {{
        $root = ""$($d):\"";
        if ($openOnly) {{
            Start-Process 'explorer.exe' -ArgumentList $root;
            Write-Output ""SUCCESS:EXPLORER:$root"";
            return;
        }}
        $candidates = @('setup.exe', 'Setup.exe', 'setup64.exe', 'Setup64.exe', 'install.exe', 'Install.exe', 'autorun.exe', 'installer.exe');
        $found = $null;
        foreach ($c in $candidates) {{
            $check = Join-Path $root $c;
            if (Test-Path $check) {{ $found = $check; break; }}
        }}
        if (-not $found) {{
            $inf = Join-Path $root 'autorun.inf';
            if (Test-Path $inf) {{
                $lines = Get-Content $inf -ErrorAction SilentlyContinue;
                foreach ($l in $lines) {{
                    if ($l -match '^\s*open\s*=\s*(.+)$') {{
                        $rawTarget = $matches[1].Trim('""').Trim();
                        $exeOnly = ($rawTarget -split '\s+')[0].Trim();
                        $cand = Join-Path $root $exeOnly;
                        if (Test-Path $cand) {{ $found = $cand; break; }}
                        $candFull = Join-Path $root $rawTarget;
                        if (Test-Path $candFull) {{ $found = $candFull; break; }}
                    }}
                }}
            }}
        }}
        if (-not $found) {{
            $sub = Get-ChildItem -Path $root -Filter 'setup.exe' -Recurse -Depth 2 -ErrorAction SilentlyContinue | Select-Object -First 1;
            if ($sub) {{ $found = $sub.FullName; }}
        }}
        if ($found) {{
            $wDir = [System.IO.Path]::GetDirectoryName($found);
            if ($elevate) {{
                Start-Process -FilePath $found -WorkingDirectory $wDir -Verb RunAs;
            }} else {{
                Start-Process -FilePath $found -WorkingDirectory $wDir;
            }}
            Write-Output ""SUCCESS:SETUP:$found"";
        }} else {{
            Start-Process 'explorer.exe' -ArgumentList $root;
            Write-Output ""SUCCESS:EXPLORER:$root"";
        }}
    }} else {{
        Start-Process 'explorer.exe' -ArgumentList ""`""$iso`"""";
        Write-Output ""WARNING:DEFAULT_OPEN"";
    }}
}} catch {{
    $err = $_.Exception.Message;
    Write-Output ""ERROR:$err"";
    try {{ Start-Process 'explorer.exe' -ArgumentList ""`""$iso`""""; }} catch {{ }}
}}";

                    string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        WorkingDirectory = baseDir,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8,
                        StandardErrorEncoding = System.Text.Encoding.UTF8
                    };

                    using var proc = new Process { StartInfo = psi };
                    proc.Start();

                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();

                    using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    try
                    {
                        await proc.WaitForExitAsync(timeoutCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        try { if (!proc.HasExited) proc.Kill(true); } catch { }
                        return (false, "El montaje de la imagen superó el tiempo límite de espera de 35 segundos.");
                    }

                    string stdout = (await stdoutTask).Trim();
                    string stderr = (await stderrTask).Trim();

                    if (stdout.Contains("SUCCESS:SETUP:"))
                    {
                        int idx = stdout.IndexOf("SUCCESS:SETUP:");
                        string setupPath = stdout.Substring(idx + "SUCCESS:SETUP:".Length).Split(new[] { '\r', '\n' })[0].Trim();
                        return (true, $"Se montó la imagen e inició el instalador: {Path.GetFileName(setupPath)}. Continúa con el asistente en pantalla.");
                    }
                    else if (stdout.Contains("SUCCESS:EXPLORER:"))
                    {
                        int idx = stdout.IndexOf("SUCCESS:EXPLORER:");
                        string drive = stdout.Substring(idx + "SUCCESS:EXPLORER:".Length).Split(new[] { '\r', '\n' })[0].Trim();
                        if (openExplorerOnly)
                        {
                            return (true, $"Se montó la imagen en la unidad {drive} y se abrió en el Explorador.");
                        }
                        else
                        {
                            return (false, $"Se montó la imagen en la unidad {drive}, pero no se detectó un ejecutable instalador (setup.exe, install.exe ni autorun.inf). Se abrió la unidad en el Explorador para inspección manual.");
                        }
                    }
                    else if (stdout.Contains("WARNING:DEFAULT_OPEN"))
                    {
                        if (openExplorerOnly)
                        {
                            return (true, "Se abrió la imagen con la asociación predeterminada de Windows.");
                        }
                        else
                        {
                            return (false, "No se pudo montar la imagen como unidad virtual para iniciar el instalador. Se abrió con la asociación predeterminada de Windows.");
                        }
                    }
                    else if (stdout.Contains("ERROR:"))
                    {
                        int idx = stdout.IndexOf("ERROR:");
                        string err = stdout.Substring(idx + "ERROR:".Length).Split(new[] { '\r', '\n' })[0].Trim();
                        return (false, $"Error al montar la imagen: {err}");
                    }

                    if (!string.IsNullOrWhiteSpace(stderr))
                    {
                        return (false, $"Error en el proceso de montaje: {stderr}");
                    }

                    return (openExplorerOnly, openExplorerOnly ? "Imagen montada correctamente en el sistema." : "No se pudo confirmar el inicio del instalador en la imagen montada.");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ProcessRunner] Error en RunIsoAsync: {ex.Message}");
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = fullIsoPath,
                            UseShellExecute = true
                        });
                        if (openExplorerOnly)
                        {
                            return (true, "Se abrió la imagen con el explorador tras una advertencia en el montaje.");
                        }
                        else
                        {
                            return (false, $"Falló el montaje del instalador: {ex.Message}. Se abrió la imagen en el Explorador.");
                        }
                    }
                    catch
                    {
                        return (false, $"No se pudo montar ni abrir la imagen de disco: {ex.Message}");
                    }
                }
            });
        }

        /// <summary>
        /// Desmonta / expulsa de forma limpia la imagen ISO del sistema.
        /// </summary>
        public static void DismountIso(string isoPath)
        {
            if (string.IsNullOrWhiteSpace(isoPath)) return;

            string baseDir = PortableManager.BaseDirectory;
            string fullIsoPath = Path.IsPathRooted(isoPath) ? isoPath : Path.Combine(baseDir, isoPath);

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    string escapedPath = fullIsoPath.Replace("'", "''");
                    string script = $@"
$iso = '{escapedPath}';
try {{
    Dismount-DiskImage -ImagePath $iso -ErrorAction SilentlyContinue | Out-Null;
}} catch {{ }}";

                    string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        WorkingDirectory = baseDir
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(10000);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ProcessRunner] Error en DismountIso: {ex.Message}");
                }
            });
        }
    }
}
