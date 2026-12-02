namespace RenoDXMfgUnlocker;

/// <summary>Generation identity, not path equality, prevents A-B-A/stale-rule publication.</summary>
internal sealed class ShadowAnalysisCoordinator
{
    internal sealed class Ticket
    {
        internal string Context {get;}internal long Generation {get;}internal CancellationToken Token {get;}
        private readonly CancellationTokenSource source=new();
        internal Ticket(string context,long generation){Context=context;Generation=generation;Token=source.Token;}
        internal void Cancel(){source.Cancel();source.Dispose();}
    }
    private readonly object sync=new();private long generation;private Ticket? current;
    internal Ticket Begin(string context){Ticket? previous;Ticket next;lock(sync){previous=current;current=next=new(context,++generation);}previous?.Cancel();return next;}
    internal void Invalidate(){Ticket? previous;lock(sync){previous=current;current=null;generation++;}previous?.Cancel();}
    internal bool IsCurrent(Ticket ticket){lock(sync)return ReferenceEquals(current,ticket)&&!ticket.Token.IsCancellationRequested;}
    internal bool TryPublish(Ticket ticket,long evaluatedRulesGeneration,long currentRulesGeneration,Action publish){
        lock(sync){if(!ReferenceEquals(current,ticket)||ticket.Token.IsCancellationRequested||evaluatedRulesGeneration!=currentRulesGeneration)return false;publish();return true;}
    }
}
