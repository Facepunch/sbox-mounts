using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class TeamMaster : MapEntity, IMapMaster
{
	[Property] public int TeamIndex { get; set; }
	[Property] public bool AnyTeam { get; set; }
	[Property] public bool FireOnce { get; set; }

	internal static TeamMaster Create( Entity entity )
	{
		var master = MapBuilder.CreatePoint( entity ).AddComponent<TeamMaster>();
		master.TeamIndex = entity.GetInt( "teamindex" );
		master.AnyTeam = (entity.SpawnFlags & 2) != 0;
		master.FireOnce = (entity.SpawnFlags & 1) != 0;
		master.UsesTargetOutput = true;
		master.OutputUse = entity.GetInt( "triggerstate" ) switch { 0 => UseType.Off, 2 => UseType.Toggle, _ => UseType.On };
		return master;
	}

	// Half-Life's non-teamplay rules accept every activator and give it team index -1.
	public bool Allows( GameObject activator ) => activator.IsValid() || (TeamIndex < 0 && AnyTeam);

	public override void SetValue( float value, GameObject activator = null )
	{
		if ( Networking.IsHost && CanTrigger && IsMasterTriggered( activator ) ) TeamIndex = -1;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !IsMasterTriggered( activator ) || !Allows( activator ) ) return;
		Fire( OnTrigger, activator, detached: FireOnce );
		if ( FireOnce ) Kill();
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
