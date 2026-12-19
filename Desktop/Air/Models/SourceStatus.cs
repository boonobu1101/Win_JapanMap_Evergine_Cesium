using Win_AirMap.Infrastructure;

namespace Win_AirMap.Models;

public sealed class SourceStatus : ObservableObject
{
    private string _status = "OFF";
    private string _message = "disabled";
    private DateTime _lastPoll = DateTime.MinValue;
    private DateTime _nextAllowed = DateTime.MinValue;
    private int _lastCount;
    private int _failCount;
    private int _nextPollSeconds;
    private int _cooldownRemainingSeconds;
    private string _errorText = "";

    public SourceStatus(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public string Message
    {
        get => _message;
        set => SetProperty(ref _message, value);
    }

    public DateTime LastPoll
    {
        get => _lastPoll;
        set
        {
            if (SetProperty(ref _lastPoll, value))
            {
                OnPropertyChanged(nameof(LastPollText));
            }
        }
    }

    public DateTime NextAllowed
    {
        get => _nextAllowed;
        set => SetProperty(ref _nextAllowed, value);
    }

    public int LastCount
    {
        get => _lastCount;
        set => SetProperty(ref _lastCount, value);
    }

    public int FailCount
    {
        get => _failCount;
        set => SetProperty(ref _failCount, value);
    }

    public int NextPollSeconds
    {
        get => _nextPollSeconds;
        set => SetProperty(ref _nextPollSeconds, value);
    }

    public int CooldownRemainingSeconds
    {
        get => _cooldownRemainingSeconds;
        set => SetProperty(ref _cooldownRemainingSeconds, value);
    }

    public string ErrorText
    {
        get => _errorText;
        set => SetProperty(ref _errorText, value);
    }

    public string LastPollText => LastPoll == DateTime.MinValue ? "" : LastPoll.ToString("HH:mm:ss");
}
