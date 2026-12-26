using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Native movement runs on the owning peer. Resolve the same immutable
// region table as the scripts, but keep floor history local to this pawn.
public sealed class FootCeiling : Component, IScenePhysicsEvents
{
	FootScene source;
	LevelData.CityFloors floors;
	Component[] movers;
	PlayerController pawn;
	int previous = -1;
	float duck;

	void Bind( LevelData.CityFloors bank )
	{
		floors = bank;
		previous = -1;
		duck = 0;
		pawn = null;
		movers = null;
		if ( bank == null ) return;
		movers = new Component[bank.Count];
		foreach ( var child in GameObject.Children )
		{
			if ( child.GetComponent<EchoFloor>() is not {} floor ) continue;
			if ( child.GetComponent<SewerSurface>() is {} city ) movers[floor.Region] = city;
			else if ( child.GetComponent<EchoControl>() is {} control ) movers[floor.Region] = control;
		}
	}

	void IScenePhysicsEvents.PostPhysicsStep()
	{
		if ( Scene.IsEditor || !Active ) return;
		if ( source?.Floors == null )
		{
			var path = GetComponent<EchoView>()?.SourcePath;
			if ( string.IsNullOrEmpty( path ) ) return;
			source = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) as FootScene;
		}
		if ( floors != source?.Floors ) Bind( source?.Floors );
		if ( floors == null ) return;

		if ( !pawn.IsValid() || !pawn.Active || pawn.IsProxy )
		{
			pawn = null;
			previous = -1;
			duck = 0;
			foreach ( var p in Scene.GetAllComponents<PlayerController>() )
				if ( p.Active && !p.IsProxy ) { pawn = p; break; }
			if ( pawn == null ) return;
		}
		var body = pawn.Body;
		if ( !body.IsValid() || body.Tags.Has( "noclip" ) || pawn.GetComponentInParent<BaseChair>().IsValid() )
		{
			previous = -1;
			duck = 0;
			return;
		}

		const float scale = PcMeshes.Scale;
		var feet = WorldTransform.PointToLocal( pawn.WorldPosition );
		var ground = pawn.GroundObject;
		if ( ground.IsValid() && ground.GetComponent<EchoFloor>() is {} floor )
			previous = floor.Region;
		int region = floors.Find( feet, previous, movers );
		previous = region;
		float stance = duck;
		duck = Math.Clamp( duck + (pawn.IsDucking ? Time.Delta : -Time.Delta), 0, .2f );
		if ( region < 0 ) return;
		float z = feet.z / scale;
		float limit = floors.Limit( region, z, stance );
		if ( limit >= z ) return;

		// In low passages do not push a native hull through its support.
		// Include live lifts and props that are not in the static floor bank.
		if ( !pawn.IsOnGround )
		{
			var target = WorldTransform.PointToWorld( feet.WithZ( limit * scale ) );
			var hit = Scene.Trace.Ray( pawn.WorldPosition, target )
				.IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger" ).Run();
			if ( !hit.StartedSolid ) pawn.WorldPosition = hit.Hit ? hit.EndPosition : target;
		}
		var velocity = body.Velocity;
		float rise = velocity.Dot( WorldRotation.Up );
		if ( rise > 0 ) body.Velocity = velocity - WorldRotation.Up * rise;
	}

	protected override void OnDisabled()
	{
		source = null;
		Bind( null );
	}
}
