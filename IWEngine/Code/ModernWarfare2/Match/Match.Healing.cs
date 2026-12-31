namespace IWEngine.ModernWarfare2;

public sealed partial class Match
{
	/// <summary>Those who have less than this share of their health see red.</summary>
	const float Reddens = 0.55f;
	readonly Pain _pain = new( Reddens );

	void Breathe()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || Phase != MatchPhase.Play || !ClassicRules || Mount?.Sounds is not { } sounds ) return;
		_pain.Breathe( sounds, Me );
	}
}
