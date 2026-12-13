namespace CrossLab.Contracts.System;

public sealed record SystemInfoDto(
    string Name,
    string Version,
    string Environment,
    DateTimeOffset ServerTime);
