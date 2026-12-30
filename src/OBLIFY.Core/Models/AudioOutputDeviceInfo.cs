namespace OBLIFY.Core.Models;

/// <summary>A selectable audio output exposed by the active audio backend.</summary>
public sealed record AudioOutputDeviceInfo(string Id, string Name);
