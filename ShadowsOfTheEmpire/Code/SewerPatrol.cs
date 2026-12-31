using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record SewerPatrol( Patrol Data, Vector4 Pose, float Goal, float Phase, float Reload );

	internal SewerPatrol[] BuildSewerPatrols( GameObject world, EchoEncounter combat )
		=> BuildCityPatrols( 25, world, combat );

	internal SewerPatrol[] BuildPalacePatrols( int number, GameObject world, EchoEncounter combat )
		=> BuildCityPatrols( number, world, combat );

	internal SewerPatrol[] BuildCityPatrols( int number, GameObject world, EchoEncounter combat, PcMeshes meshes = null, string name = null )
	{
		var groups = ReadGroups();
		var group = groups.Find( g => g.Type == 0x50617472 );
		var models = meshes == null ? null : new Rig[6];
		bool freighter = number is 20 or 21 or 22;
		bool palace = number is 26 or 27;
		Require( group.Count == (number switch { 20 => 4, 21 or 22 => 10, 25 => 13, 26 => 10, 27 => 7, _ => -1 }) && group.Stride == 368 );
		var patrols = new SewerPatrol[group.Count];
		for ( int i = 0; i < group.Count; i++ )
		{
			int offset = group.Offset + i * group.Stride;
			int p = objectOrigin + offset;
			int I( int field ) => Big( p + field );
			float F( int field ) => BitConverter.Int32BitsToSingle( I( field ) );
			Vector3 V( int field ) => Position( p + field, true );
			var obj = Resolve( groups, I( 108 ) );
			int q = Payload( I( 108 ), 160 );
			bool parked = (I( 0 ) & 4096) != 0;
			Require( obj.Type == Dfob && Big( q + 148 ) == offset && Big( q + 128 ) == I( 340 ) &&
				Big( q + 152 ) == 0 && Resolve( groups, I( 328 ) ).Type == 0x48756d6e &&
				parked == (number switch { 20 or 21 or 22 => false, 25 => i == 12, 26 => i is 1 or 9, _ => i == 3 }) && parked == (Position( q + 76, true ).z == -2000) );
			if ( parked ) continue;
			bool moving = !palace && i is 6 or 7;
			bool awake = moving || (number == 26 && i is 5 or 6) || (number == 27 && i == 0);
			Rig model = null;
			if ( freighter )
			{
				int kind = I( 116 );
				Require( kind is 0 or 3 or 4 or 5 && I( 124 ) == 30 && I( 120 ) == (number == 22 && i is 0 or 5 or 7 or 8 ? 0 : 1) );
				model = models[kind] ??= PatrolRig( p, meshes, $"{name}/patr{kind}" );
			}
			else Require( I( 112 ) == (moving ? i + 7 : awake ? 0xc : 0x100c) && I( 116 ) == (palace ? 0 : 2) &&
				I( 120 ) == (moving ? 0 : 1) && I( 124 ) == (palace ? 30 : 20) && V( 4 ) == V( 76 ) &&
				F( 20 ) == 0 && F( 24 ) == 0 && V( 216 ) == Vector3.Zero && V( 312 ) == Vector3.Zero );
			var data = new Patrol( I( 116 ), I( 112 ), I( 124 ), V( 4 ), F( 16 ), F( 96 ), F( 100 ), F( 104 ),
				F( 128 ), F( 132 ), F( 136 ), F( 160 ), F( 164 ), [V( 168 ), V( 180 ), V( 192 )],
				F( 208 ), F( 212 ), V( 216 ), F( 236 ), F( 240 ), F( 244 ), F( 248 ), F( 256 ), F( 260 ), model );
			// 40357E decomposes the active aiming matrix, not the serialized
			// geometry node or target angles. This distinction matters for 6/7.
			const float degrees = 180 / MathF.PI;
			var pose = new Vector4( MathF.Atan2( F( 268 ), F( 264 ) ) * degrees,
				MathF.Asin( F( 288 ) ) * degrees, F( 232 ), freighter ? F( 204 ) : 0 );
			patrols[i] = new( data, pose, F( 228 ), F( 252 ), F( 140 ) );

			if ( freighter )
			{
				var droid = new GameObject( true, $"Freighter Patr {i} Dfob {obj.Index}" ) { Parent = world };
				droid.LocalPosition = data.Start * PcMeshes.Scale;
				droid.LocalRotation = Rotation.FromYaw( data.Heading );
				droid.Tags.Add( "npc" );
				droid.Tags.Add( "imperial" );
				var controller = droid.AddComponent<GallPatrol>();
				controller.Encounter = combat;
				controller.Level = number;
				controller.Index = i;
				controller.Dfob = obj.Index;
				controller.Campaign = true;
				continue;
			}
			var actor = world.Children.Single( x => x.Name == $"City Patr {i} Dfob {obj.Index}" );
			var root = actor.Children.Single();
			var joint = root.Children.Single();
			Require( root.Name == $"Node {ReadRoot( I( 340 ), default ).Node}" &&
				joint.Name == $"Node {ReadRoot( I( palace ? 348 : 344 ), default ).Node}" );
			actor.LocalPosition = data.Start * PcMeshes.Scale;
			actor.LocalRotation = Rotation.FromYaw( data.Heading );
			root.LocalPosition = Vector3.Zero;
			root.LocalRotation = Rotation.Identity;
			joint.LocalRotation = palace ? Rotation.FromYaw( pose.z ) : Rotation.FromYaw( pose.x ) * Rotation.FromRoll( pose.y );
			actor.Tags.Add( "npc" );
			var ai = actor.AddComponent<GallPatrol>();
			ai.Encounter = combat;
			ai.Level = number;
			ai.Index = i;
			ai.Dfob = obj.Index;
			if ( palace ) actor.Tags.Add( "xizor" );
		}
		return patrols;
	}
}

public sealed partial class GallPatrol
{
	[Property] public int Dfob { get; set; }
	SewerScripts scripts;
	bool Freighter => Level is 20 or 21 or 22;
	bool City => Level is 25 or 26 or 27;
	bool AreaActive => Encounter.Level is not (26 or 27) || scripts.IsValid() && scripts.Linked( Dfob );

	void BindSewer( LevelData.SewerPatrol entry )
	{
		data = entry.Data;
		if ( Freighter ) joints = data.Model.Attach( GameObject, true, patrol: true );
		else
		{
			var root = GameObject.Children.Single();
			joints = [root, root.Children.Single()];
		}
		if ( !Networking.IsHost ) return;
		if ( Encounter.Level is 26 or 27 ) scripts = GetComponentInParent<SewerScripts>();
		awake = !Has( 0x1000 );
		moving = Freighter ? Level == 22 && Index is 0 or 5 or 7 or 8 : awake && data.Kind == 2;
		waypoint = data.Flags & 3;
		Pose = entry.Pose;
		scanGoal = entry.Goal;
		bobPhase = entry.Phase;
		reload = entry.Reload;
	}

	// 402C60 and 402E9F. Clear polling and return from state dispatch
	// before running the separate movement callback. Arrival ends travel.
	bool SewerState( PlayerController player )
	{
		if ( moving ) return true;
		timer -= Step;
		if ( timer > 0 ) return awake;
		float distance = (WorldPosition - player.WorldPosition).LengthSquared;
		if ( !awake )
		{
			float wake = data.Wake * Unit;
			if ( ImperialTargets.IgnorePlayers || distance > wake * wake ) { timer = .5f; return false; }
			awake = true;
			timer = 0;
			return true;
		}
		float sleep = data.Sleep * Unit;
		if ( distance >= sleep * sleep )
		{
			Sleep();
			timer = .5f;
			return false;
		}
		moving = true;
		timer = data.Travel;
		return true;
	}
}
