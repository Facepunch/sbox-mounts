namespace GoldSrc.HalfLife;

public sealed partial class Nihilanth
{
	/// <summary>Destination for the teleport orb. A scene may also handle the hit through OnTeleport.</summary>
	[Property] public GameObject TeleportDestination { get; set; }
	[Property] public System.Action<GameObject> OnTeleport { get; set; }
	int _teleportStage = 1;

	bool FindTeleport( out Maps.MapEntity leaving, out Maps.MovementTrigger touch )
	{
		var map = GetComponent<Maps.Monster>()?.Map;
		leaving = map?.Find( $"n_leaving{_teleportStage}" );
		touch = map?.Find( $"n_teleport{_teleportStage}" ) as Maps.MovementTrigger;
		if ( leaving.IsValid() || touch.IsValid() || TeleportDestination.IsValid() || OnTeleport is not null ) return true;
		if ( map.IsValid() ) _teleportStage++;
		return false;
	}
	readonly List<Npc> _reinforcements = [];

	void FireTeleport( GameObject enemy, Maps.MapEntity leaving, Maps.MovementTrigger touch )
	{
		var hand = Renderer.GetAttachment( "attachment3" )?.Position ?? WorldPosition;
		var velocity = WorldPosition - hand;
		velocity = velocity.WithZ( velocity.z * 0.2f );
		EmitSound( "x/x_attack", WorldPosition, attenuation: 0.2f );
		NpcProjectile.Fire<NihilanthTeleport>( GameObject, null, 0, enemy, hand, velocity.Normal, velocity.Length, orb => { orb.Leaving = leaving; orb.TouchTrigger = touch; } );
	}

	internal void SummonReinforcement( Vector3 contact, Vector3 normal )
	{
		_reinforcements.RemoveAll( friend => !friend.IsValid() || friend.Health <= 0 );
		if ( _reinforcements.Count >= 3 ) return;
		var outside = contact + normal * 40;
		bool airborne = Game.Random.Int( 0, 1 ) == 0;
		var map = Scene.GetAllComponents<Maps.MapState>().FirstOrDefault( x => x.MountIdent == "hl1" );
		if ( map.IsValid() )
		{
			if ( map.NearestVisibleNode( contact + normal, airborne ) is { } node )
			{
				if ( airborne ) SpawnFriend<AlienController>( node );
				else SpawnFriend<Vortigaunt>( node );
			}
			return;
		}
		if ( airborne )
		{
			SpawnFriend<AlienController>( outside + Vector3.Up * 64 );
			return;
		}
		if ( Scene.NavMesh.GetClosestPoint( outside ) is { } floor ) SpawnFriend<Vortigaunt>( floor );
	}

	void SpawnFriend<T>( Vector3 origin ) where T : Npc
	{
		var definition = Game.TypeLibrary.GetType( typeof( T ) ).GetAttribute<NpcDefinitionAttribute>();
		var half = new Vector3( definition.Radius, definition.Radius, definition.Height * 0.5f );
		var center = origin + Vector3.Up * (half.z + 1);
		var trace = Scene.Trace.Box( new BBox( -half, half ), center, center + Vector3.Up ).WithoutTags( "trigger" ).Run();
		if ( trace.StartedSolid || trace.Hit ) return;
		var prefab = GameObject.GetPrefab( $"mount://hl1/entities/npcs/{definition.ClassName}.prefab" );
		if ( !prefab.IsValid() ) return;
		var friend = prefab.Clone( new Transform( origin, WorldRotation ) );
		_reinforcements.Add( friend.GetComponent<T>() );
		friend.NetworkSpawn( true, null );
		EmitSound( "debris/beamstart7.wav", origin );
	}
}
