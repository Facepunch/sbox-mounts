namespace IWEngine.CallOfDuty2;

public sealed partial class Match
{
	readonly Pain _pain = new( Wounds.NearDeath );

	void Breathe()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || Phase != MatchPhase.Play || !ClassicRules || Mount?.Sounds is not { } sounds ) return;
		_pain.Breathe( sounds, Me );
	}
}
