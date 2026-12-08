using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class PlayerTeam : MapEntity
{
	[Property] public bool FireOnce { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		// Half-Life's non-teamplay rules ignore team changes, including the kill and gib flags.
		// The entity still consumes an allowed one-shot use.
		if ( Networking.IsHost && FireOnce && CanTrigger && IsMasterTriggered( activator ) ) Kill();
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
