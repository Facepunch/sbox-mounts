using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

[Title( "Rappelling Human Grunt" ), Category( "Half-Life" )]
[NpcDefinition( "monster_grunt_repel", "hgrunt", MonsterClass.HumanMilitary, 0, 0, 0, 0 )]
public class GruntRepel : MapEntity
{
	[Property] public string GruntPrefab { get; set; } = HumanGrunt.DeploymentPrefab;

	[Property, Hide] public Dictionary<string, string> ChildProperties { get; set; }
	bool _deployed;

	internal void ApplyMapProperties( Bsp.Entity entity ) => ChildProperties = new( entity.KeyValues );
	internal virtual void ConfigureGrunt( Npc grunt, Bsp.Entity entity ) { }

	protected override void OnStart()
	{
		if ( string.IsNullOrEmpty( TargetName ) ) Trigger();
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || _deployed || !IsMasterTriggered( activator ) ) return;
		_deployed = Deploy() is not null;
	}

	internal Npc Deploy()
	{
		var start = WorldPosition;
		if ( !Map.IsValid() && Scene.Trace.Ray( start + Vector3.Up * 8, start + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).Run().Hit )
		{
			var ceiling = Scene.Trace.Ray( start + Vector3.Up * 8, start + Vector3.Up * 280 ).IgnoreGameObjectHierarchy( GameObject ).Run();
			start = ceiling.EndPosition - Vector3.Up * 72;
			if ( start.z < WorldPosition.z ) start = WorldPosition;
		}
		return Npc.DeployRappelling<Npc>( GruntPrefab, new Transform( start, WorldRotation ), Map.IsValid() ? Map.GameObject : GameObject,
			grunt =>
			{
				if ( ChildProperties is not null ) ConfigureGrunt( grunt, new Bsp.Entity( ChildProperties ) );
			} );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
