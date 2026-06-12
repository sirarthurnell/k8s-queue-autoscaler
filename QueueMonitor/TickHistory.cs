namespace QueueMonitor;

public class TickHistory
{
    private readonly int _scaleDownConfirmationTicks;
    private int? _lastDesiredReplicas;
    private int _sameScaleDownSuggestionCount;

    public TickHistory(int scaleDownConfirmationTicks = 5)
    {
        _scaleDownConfirmationTicks = scaleDownConfirmationTicks;
    }

    public bool MustRescale(int currentReplicas, int desiredReplicas)
    {
        // Scale up immediately.
        if (desiredReplicas > currentReplicas)
        {
            Reset(desiredReplicas);
            return true;
        }

        // No change needed.
        if (desiredReplicas == currentReplicas)
        {
            Reset(desiredReplicas);
            return false;
        }

        // Scale down only after N consecutive equal recommendations.
        if (_lastDesiredReplicas == desiredReplicas)
        {
            _sameScaleDownSuggestionCount++;
        }
        else
        {
            _lastDesiredReplicas = desiredReplicas;
            _sameScaleDownSuggestionCount = 1;
        }

        return _sameScaleDownSuggestionCount >= _scaleDownConfirmationTicks;
    }

    private void Reset(int desiredReplicas)
    {
        _lastDesiredReplicas = desiredReplicas;
        _sameScaleDownSuggestionCount = 0;
    }

    public void Clear()
    {
        _lastDesiredReplicas = null;
        _sameScaleDownSuggestionCount = 0;
    }
}