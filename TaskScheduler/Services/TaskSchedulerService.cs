using Microsoft.Win32.TaskScheduler;
using System.Diagnostics;
using System.Text;
using TaskSchedulerApp.Models;
using Task = Microsoft.Win32.TaskScheduler.Task;

namespace TaskSchedulerApp.Services;

public class TaskSchedulerService : IDisposable
{
    private TaskService? _taskService;

    public TaskService Service => _taskService ??= new TaskService();

    public FolderNode GetFolderTree()
    {
        var root = new FolderNode
        {
            Name = "Task Scheduler Library",
            FullPath = "\\",
            IsExpanded = true
        };
        PopulateChildren(Service.RootFolder, root);
        return root;
    }

    private void PopulateChildren(TaskFolder folder, FolderNode node)
    {
        try
        {
            foreach (var sub in folder.SubFolders)
            {
                try
                {
                    var child = new FolderNode
                    {
                        Name = sub.Name,
                        FullPath = sub.Path
                    };
                    PopulateChildren(sub, child);
                    node.Children.Add(child);
                }
                catch
                {
                    // Skip inaccessible subfolder
                }
            }
        }
        catch
        {
            // SubFolders enumeration failed entirely
        }
        node.Children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    public List<TaskItemModel> GetTasks(string folderPath)
    {
        var result = new List<TaskItemModel>();
        try
        {
            var folder = Service.GetFolder(folderPath);
            if (folder == null) return result;

            TaskCollection tasks;
            try { tasks = folder.Tasks; }
            catch { return FallbackGetTasks(folderPath); }

            int count;
            try { count = tasks.Count; }
            catch
            {
                try
                {
                    foreach (var t in tasks)
                    {
                        try { result.Add(MapTask(t)); } catch { }
                    }
                }
                catch { }
                return result.Count > 0 ? result : FallbackGetTasks(folderPath);
            }

            for (int i = 0; i < count; i++)
            {
                try { result.Add(MapTask(tasks[i])); }
                catch { }
            }
        }
        catch { }

        // Fallback: use schtasks.exe to find tasks the COM API missed.
        // Always merge so partially-returned results are supplemented.
        try
        {
            var fallback = FallbackGetTasks(folderPath);
            var existingNames = new HashSet<string>(result.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var task in fallback)
            {
                if (!existingNames.Contains(task.Name))
                    result.Add(task);
            }
        }
        catch { }

        return result;
    }

    /// <summary>
    /// Uses schtasks.exe /query as a fallback to enumerate tasks that the
    /// COM ITaskFolder.GetTasks() call cannot see (security / impersonation).
    /// </summary>
    private List<TaskItemModel> FallbackGetTasks(string folderPath)
    {
        var result = new List<TaskItemModel>();
        try
        {
            var normalizedFolder = folderPath.TrimEnd('\\');
            if (string.IsNullOrEmpty(normalizedFolder)) normalizedFolder = "\\";

            var psi = new ProcessStartInfo("schtasks.exe", "/query /FO CSV /V /NH")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.GetEncoding(850)
            };

            using var proc = Process.Start(psi);
            if (proc == null) return result;

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(10000);

            // CSV columns (verbose, /V):
            //  0 HostName, 1 TaskName, 2 Next Run Time, 3 Status,
            //  4 Logon Mode, 5 Last Run Time, 6 Last Result, 7 Author,
            //  8 Task To Run, 9 Start In, 10 Comment, 11 Scheduled Task State, ...
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = ParseCsvLine(line);
                if (fields.Length < 12) continue;

                var fullTaskName = fields[1]; // e.g. \GoogleSystem\GoogleUpdater\TaskName
                var taskFolderPart = fullTaskName.LastIndexOf('\\') is var li && li > 0
                    ? fullTaskName[..li]
                    : "\\";

                if (!string.Equals(taskFolderPart, normalizedFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = fullTaskName[(fullTaskName.LastIndexOf('\\') + 1)..];

                // Try to get full details via COM first
                Task? comTask = null;
                try { comTask = Service.GetTask(fullTaskName); }
                catch { }

                if (comTask != null)
                {
                    try { result.Add(MapTask(comTask)); continue; }
                    catch { }
                }

                // Build from schtasks output
                result.Add(new TaskItemModel
                {
                    Name = name,
                    Path = folderPath,
                    Status = fields[3] switch
                    {
                        "Running" => "Running",
                        "Ready" => "Ready",
                        "Disabled" => "Disabled",
                        _ => fields[3]
                    },
                    Enabled = !string.Equals(fields[11], "Disabled", StringComparison.OrdinalIgnoreCase),
                    NextRunTime = fields[2],
                    LastRunTime = fields[5],
                    LastRunResult = fields[6],
                    Author = fields[7],
                    Description = fields.Length > 10 ? fields[10] : "",
                    Actions = string.IsNullOrWhiteSpace(fields[8]) ? [] : [$"Start a program - {fields[8]}"]
                });
            }
        }
        catch { }
        return result;
    }

    private static string[] ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (var c in line)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (c == ',' && !inQuotes) { fields.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields.ToArray();
    }

    public List<TaskItemModel> GetRunningTasks()
    {
        var result = new List<TaskItemModel>();
        try
        {
            var running = Service.GetRunningTasks(true);
            foreach (var rt in running)
            {
                try
                {
                    var task = Service.GetTask(rt.Path);
                    if (task != null)
                        result.Add(MapTask(task));
                    else
                        result.Add(new TaskItemModel
                        {
                            Name = rt.Name,
                            Path = rt.Path.LastIndexOf('\\') is var li && li > 0 ? rt.Path[..li] : "\\",
                            Status = "Running"
                        });
                }
                catch
                {
                    result.Add(new TaskItemModel { Name = rt.Name, Status = "Running" });
                }
            }
        }
        catch { }
        return result;
    }

    public TaskItemModel? GetTask(string fullPath)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            return task != null ? MapTask(task) : null;
        }
        catch
        {
            return null;
        }
    }

    public void RunTask(string fullPath)
    {
        var task = Service.GetTask(fullPath);
        task?.Run();
    }

    public void EndTask(string fullPath)
    {
        var task = Service.GetTask(fullPath);
        task?.Stop();
    }

    public void EnableTask(string fullPath, bool enabled)
    {
        var task = Service.GetTask(fullPath);
        if (task != null)
        {
            task.Definition.Settings.Enabled = enabled;
            task.RegisterChanges();
        }
    }

    public void DeleteTask(string fullPath)
    {
        var task = Service.GetTask(fullPath);
        if (task != null)
        {
            var folder = Service.GetFolder(System.IO.Path.GetDirectoryName(fullPath)?.Replace("/", "\\") ?? "\\");
            folder?.DeleteTask(task.Name);
        }
    }

    public bool ExportTask(string fullPath, string filePath)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return false;
            File.WriteAllText(filePath, task.Xml);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool ImportTask(string folderPath, string name, string xmlContent)
    {
        try
        {
            var folder = Service.GetFolder(folderPath);
            if (folder == null) return false;
            var td = Service.NewTask();
            td.XmlText = xmlContent;
            folder.RegisterTaskDefinition(name, td);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void CreateFolder(string parentPath, string name)
    {
        var folder = Service.GetFolder(parentPath);
        folder?.CreateFolder(name);
    }

    public void DeleteFolder(string path)
    {
        var parentPath = System.IO.Path.GetDirectoryName(path)?.Replace("/", "\\") ?? "\\";
        var name = System.IO.Path.GetFileName(path);
        var parent = Service.GetFolder(parentPath);
        parent?.DeleteFolder(name);
    }

    public (bool Success, string Error) UpdateTask(string fullPath, TaskItemModel model)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");

            var def = task.Definition;
            def.RegistrationInfo.Description = model.Description;
            def.RegistrationInfo.Author = model.Author;
            def.Settings.Enabled = model.Enabled;
            def.Settings.Hidden = model.Hidden;
            def.Settings.AllowDemandStart = model.AllowDemandStart;
            def.Settings.RunOnlyIfIdle = model.IdleOnly;
            def.Settings.DisallowStartIfOnBatteries = !model.StartOnBatteries;
            def.Settings.StopIfGoingOnBatteries = model.StopOnBatteries;
            def.Settings.WakeToRun = model.WakeToRun;
            def.Settings.RunOnlyIfNetworkAvailable = model.NetworkRequired;
            def.Settings.StartWhenAvailable = model.RunOnMissed;

            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string Error) AddTriggerToTask(string fullPath, string triggerType, DateTime startTime)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");

            Microsoft.Win32.TaskScheduler.Trigger trigger = triggerType switch
            {
                "Once" => new TimeTrigger(startTime),
                "Daily" => new DailyTrigger { StartBoundary = startTime },
                "Weekly" => new WeeklyTrigger { StartBoundary = startTime, DaysOfWeek = DaysOfTheWeek.Monday },
                "AtLogon" => new LogonTrigger(),
                "AtStartup" => new BootTrigger(),
                "OnIdle" => new IdleTrigger(),
                _ => new TimeTrigger(startTime)
            };
            task.Definition.Triggers.Add(trigger);
            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string Error) RemoveTriggerFromTask(string fullPath, int index)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");
            if (index < 0 || index >= task.Definition.Triggers.Count) return (false, "Invalid index.");

            task.Definition.Triggers.RemoveAt(index);
            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string Error) AddActionToTask(string fullPath, string program, string arguments, string workingDir)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");

            task.Definition.Actions.Add(new ExecAction(program, arguments, workingDir));
            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string Error) RemoveActionFromTask(string fullPath, int index)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");
            if (index < 0 || index >= task.Definition.Actions.Count) return (false, "Invalid index.");

            task.Definition.Actions.RemoveAt(index);
            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (string Program, string Arguments, string WorkingDir)? GetActionDetails(string fullPath, int index)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return null;
            if (index < 0 || index >= task.Definition.Actions.Count) return null;

            var action = task.Definition.Actions[index];
            if (action is ExecAction exec)
                return (exec.Path ?? "", exec.Arguments ?? "", exec.WorkingDirectory ?? "");

            return (action.ToString() ?? "", "", "");
        }
        catch
        {
            return null;
        }
    }

    public (bool Success, string Error) UpdateActionInTask(string fullPath, int index, string program, string arguments, string workingDir)
    {
        try
        {
            var task = Service.GetTask(fullPath);
            if (task == null) return (false, "Task not found.");
            if (index < 0 || index >= task.Definition.Actions.Count) return (false, "Invalid index.");

            task.Definition.Actions[index] = new ExecAction(program, arguments, workingDir);
            task.RegisterChanges();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public bool CreateBasicTask(string folderPath, string name, string description,
        string triggerType, DateTime triggerTime, string actionPath, string actionArgs)
    {
        try
        {
            var td = Service.NewTask();
            td.RegistrationInfo.Description = description;
            td.RegistrationInfo.Date = DateTime.Now;

            switch (triggerType)
            {
                case "Once":
                    td.Triggers.Add(new TimeTrigger(triggerTime));
                    break;
                case "Daily":
                    td.Triggers.Add(new DailyTrigger { StartBoundary = triggerTime });
                    break;
                case "Weekly":
                    td.Triggers.Add(new WeeklyTrigger
                    {
                        StartBoundary = triggerTime,
                        DaysOfWeek = DaysOfTheWeek.Monday
                    });
                    break;
                case "AtLogon":
                    td.Triggers.Add(new LogonTrigger());
                    break;
                case "AtStartup":
                    td.Triggers.Add(new BootTrigger());
                    break;
                default:
                    td.Triggers.Add(new TimeTrigger(triggerTime));
                    break;
            }

            td.Actions.Add(new ExecAction(actionPath, actionArgs));

            var folder = Service.GetFolder(folderPath);
            folder?.RegisterTaskDefinition(name, td);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static TaskItemModel MapTask(Task task)
    {
        var model = new TaskItemModel();

        try { model.Name = task.Name; }
        catch { model.Name = "(inaccessible)"; }

        try
        {
            var p = task.Path;
            model.Path = p.LastIndexOf('\\') is var li && li > 0
                ? p[..li]
                : "\\";
        }
        catch { model.Path = "\\"; }

        try { model.Status = GetStatusString(task.State); } catch { model.Status = "Unknown"; }
        try { model.Enabled = task.Enabled; } catch { }
        try { model.LastRunTime = task.LastRunTime == DateTime.MinValue ? "Never" : task.LastRunTime.ToString("g"); } catch { model.LastRunTime = "N/A"; }
        try { model.LastRunResult = $"0x{task.LastTaskResult:X8}"; } catch { model.LastRunResult = "N/A"; }
        try { model.NextRunTime = task.NextRunTime == DateTime.MinValue ? "Never" : task.NextRunTime.ToString("g"); } catch { model.NextRunTime = "N/A"; }

        try
        {
            var def = task.Definition;
            try { model.Author = def.RegistrationInfo.Author ?? string.Empty; } catch { }
            try { model.Description = def.RegistrationInfo.Description ?? string.Empty; } catch { }
            try { model.Created = def.RegistrationInfo.Date; } catch { }
            try { model.Hidden = def.Settings.Hidden; } catch { }
            try { model.Compatibility = def.Settings.Compatibility.ToString(); } catch { }
            try { model.IdleOnly = def.Settings.RunOnlyIfIdle; } catch { }
            try { model.StartOnBatteries = !def.Settings.DisallowStartIfOnBatteries; } catch { }
            try { model.StopOnBatteries = def.Settings.StopIfGoingOnBatteries; } catch { }
            try { model.WakeToRun = def.Settings.WakeToRun; } catch { }
            try { model.NetworkRequired = def.Settings.RunOnlyIfNetworkAvailable; } catch { }
            try { model.AllowDemandStart = def.Settings.AllowDemandStart; } catch { }
            try { model.RestartOnFailure = def.Settings.RestartCount > 0; } catch { }
            try { model.Priority = (int)def.Settings.Priority; } catch { }
            try { model.MultipleInstancesPolicy = def.Settings.MultipleInstances.ToString(); } catch { }

            try { model.SecurityContext = def.Principal.UserId ?? def.Principal.GroupId ?? string.Empty; } catch { }
            try { model.RunOnlyIfLoggedOn = def.Principal.LogonType == TaskLogonType.InteractiveToken; } catch { }

            try
            {
                model.Triggers = def.Triggers.Select(t =>
                {
                    try { return FormatTrigger(t); }
                    catch { return t.TriggerType.ToString(); }
                }).ToArray();
            }
            catch { model.Triggers = []; }

            try
            {
                model.Actions = def.Actions.Select(a =>
                {
                    try { return FormatAction(a); }
                    catch { return a.ActionType.ToString(); }
                }).ToArray();
            }
            catch { model.Actions = []; }
        }
        catch
        {
            // Task definition inaccessible – return with basic info only
        }

        return model;
    }

    private static string GetStatusString(TaskState state) => state switch
    {
        TaskState.Running => "Running",
        TaskState.Ready => "Ready",
        TaskState.Disabled => "Disabled",
        TaskState.Queued => "Queued",
        _ => "Unknown"
    };

    private static string FormatTrigger(Microsoft.Win32.TaskScheduler.Trigger trigger) => trigger switch
    {
        TimeTrigger t => $"One time - At {t.StartBoundary:g}",
        DailyTrigger t => $"Daily - At {t.StartBoundary:t}, every {t.DaysInterval} day(s)",
        WeeklyTrigger t => $"Weekly - At {t.StartBoundary:t} every {t.WeeksInterval} week(s) on {t.DaysOfWeek}",
        MonthlyTrigger t => $"Monthly - At {t.StartBoundary:t} on day {string.Join(",", GetDays(t.DaysOfMonth))}",
        LogonTrigger => "At log on",
        BootTrigger => "At startup",
        IdleTrigger => "On idle",
        Microsoft.Win32.TaskScheduler.EventTrigger t => $"On event - Log: {t.Subscription}",
        RegistrationTrigger => "On task creation/modification",
        SessionStateChangeTrigger t => $"On session state change - {t.StateChange}",
        _ => trigger.ToString() ?? "Unknown trigger"
    };

    private static IEnumerable<int> GetDays(int[] days) => days.Select(d => d);

    private static string FormatAction(Microsoft.Win32.TaskScheduler.Action action) => action switch
    {
        ExecAction a => $"Start a program - {a.Path} {a.Arguments}".Trim(),
        EmailAction a => $"Send an e-mail - To: {a.To}",
        ShowMessageAction a => $"Display a message - {a.Title}",
        ComHandlerAction a => $"COM handler - {a.ClassId}",
        _ => action.ToString() ?? "Unknown action"
    };

    public void Dispose()
    {
        _taskService?.Dispose();
        GC.SuppressFinalize(this);
    }
}
