namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Wetsuit : Powerup
{
	internal static readonly ArtifactItem Item = new( Artifact.Wetsuit, player => player.GetOrAddComponent<Wetsuit>(), "Wetsuit", "progs/wetsuit.mdl",
		"items/wetsuit.prefab", "misc/weton", "items/suit2", "misc/wetsuit" );
	private TimeUntil nextBreath;

	internal void Breathe()
	{
		if ( EffectSound is null || nextBreath > 0 ) return;
		nextBreath = 7;
		MapAudio.Play( EffectSound, WorldPosition );
	}
}
