namespace Glimbar.Core.UiSupport;

public record struct GpuEngineInstance(int Pid, long Luid, int Physical, int Engine, string EngineType);
