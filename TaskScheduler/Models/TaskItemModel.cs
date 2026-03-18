namespace TaskSchedulerApp.Models;

public class TaskItemModel
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string FullPath => System.IO.Path.Combine(Path == "\\" ? "" : Path, Name).Replace("/", "\\");
    public string Status { get; set; } = string.Empty;
    public string LastRunTime { get; set; } = string.Empty;
    public string LastRunResult { get; set; } = string.Empty;
    public string NextRunTime { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime? Created { get; set; }
    public bool Enabled { get; set; }
    public string[] Triggers { get; set; } = [];
    public string[] Actions { get; set; } = [];
    public string Compatibility { get; set; } = string.Empty;
    public string SecurityContext { get; set; } = string.Empty;
    public bool RunOnlyIfLoggedOn { get; set; }
    public bool Hidden { get; set; }

    // Conditions
    public bool IdleOnly { get; set; }
    public bool StartOnBatteries { get; set; } = true;
    public bool StopOnBatteries { get; set; } = true;
    public bool WakeToRun { get; set; }
    public bool NetworkRequired { get; set; }

    // Settings
    public bool AllowDemandStart { get; set; } = true;
    public bool RunOnMissed { get; set; }
    public bool RestartOnFailure { get; set; }
    public bool StopOnTimeout { get; set; }
    public bool DeleteExpired { get; set; }
    public int Priority { get; set; } = 7;
    public string MultipleInstancesPolicy { get; set; } = "IgnoreNew";
}

public class FolderNode
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public List<FolderNode> Children { get; set; } = [];
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
}