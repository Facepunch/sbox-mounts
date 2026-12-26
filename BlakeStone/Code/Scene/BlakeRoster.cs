using Sandbox;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	[ConVar( "bstone_corpse_cleanup", ConVarFlags.Server | ConVarFlags.Replicated | ConVarFlags.GameSetting,
		Help = "Remove existing corpses when enabled and new corpses after 30 seconds." )]
	public static bool Cleanup
	{
		get => cleanup;
		set
		{
			if ( cleanup == value ) return;
			cleanup = value;
			if ( !value || !Networking.IsHost || !Game.ActiveScene.IsValid() ) return;
			foreach ( var world in Game.ActiveScene.GetAllComponents<BlakeWorld>() )
				for ( int i = world.Actors.Count - 1; i >= 0; i-- )
				{
					var actor = world.Actors[i];
					if ( actor.IsValid() && actor.State is "die" or "dead" ) actor.GameObject.Destroy();
				}
		}
	}
	[ConVar( "bstone_death_drops", ConVarFlags.Server | ConVarFlags.Replicated | ConVarFlags.GameSetting,
		Help = "Allow separately spawned Blake Stone enemies to drop items." )]
	public static bool DeathDrops
	{
		get => deathDrops;
		set
		{
			if ( deathDrops == value ) return;
			deathDrops = value;
			if ( value || !Networking.IsHost || !Game.ActiveScene.IsValid() ) return;
			foreach ( var world in Game.ActiveScene.GetAllComponents<BlakeWorld>() )
				for ( int i = world.Bonuses.Count - 1; i >= 0; i-- )
				{
					var item = world.Bonuses[i];
					if ( item.IsValid() && item.OptionalDrop ) item.GameObject.Destroy();
				}
		}
	}
	static bool cleanup, deathDrops = true;

	[Sync( SyncFlags.FromHost )] public int Skill { get; set; }
	public List<BlakeActor> Actors { get; } = [];

	internal static BlakeActor BuildActor( GameObject go, string kind )
	{
		go.Tags.Add( "blakeactor" );
		var def = ActorData.All[kind];
		var box = go.AddComponent<BoxCollider>();
		box.Scale = new Vector3( def.Width, def.Width, Height * def.HeightScale );
		box.Center = Vector3.Up * (box.Scale.z / 2);
		box.Enabled = kind != "liquid";
		var actor = go.AddComponent<BlakeActor>();
		actor.Kind = kind;
		return actor;
	}

	internal BlakeActor AddActor( ActorSpawn row, Vector3 local )
	{
		var def = ActorData.All[row.Name];
		var go = new GameObject( GameObject, true, def.Title ) { LocalPosition = local };
		go.Network.Flags |= NetworkFlags.NoTransformSync;
		var actor = BuildActor( go, row.Name );
		actor.World = this;
		actor.Position = local;
		actor.Yaw = row.Yaw;
		actor.Patrol = row.Patrol;
		actor.Ambush = row.Ambush;
		actor.Contents = row.Contents;
		actor.Parameter = row.Parameter;
		actor.Cell = row.Cell;
		actor.FixedTurret = row.Fixed;
		Actors.Add( actor );
		return actor;
	}

	internal void SpawnChild( BlakeActor parent, string name )
	{
		var child = AddActor( new( parent.Cell, name, (int)parent.Yaw, false, false, -1, -1, false ), parent.Position );
		child.ChildSpawn = true;
		if ( !child.GameObject.NetworkSpawn( true, null ) ) child.GameObject.Destroy();
	}

	internal void Drop( int index, Vector3 position, bool optional = false )
	{
		if ( index < 0 ) return;
		var (kind, _) = Placement.Lookup( index );
		if ( kind == StaticKind.None ) return;
		var go = new GameObject( GameObject, true, $"Drop {index}" ) { WorldPosition = position };
		var item = go.AddComponent<BlakeObject>();
		item.World = this;
		item.Index = index;
		item.RuntimeDrop = true;
		item.OptionalDrop = optional;
		if ( kind == StaticKind.Bonus ) Bonuses.Add( item );
		if ( !go.NetworkSpawn( true, null ) ) go.Destroy();
	}
}
