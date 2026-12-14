namespace RobloxMultiLab;

internal enum GuardMode { MutexOnly, MutexAndEvent, EventNameMutex }
internal enum RunState { Off, Waiting, Holding, Error }
