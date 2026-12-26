using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record Flyby( int ObjectIndex, Rig Rig, float First, float Rate, float Spacing, float Last );

	internal Flyby GallFlight( PcMeshes meshes, string name, bool freighter = false )
	{
		var groups = ReadGroups();
		var anim = groups.Single( x => x.Type == 0x416e696d );
		Require( anim.Count == 1 && anim.Stride == 64 );
		int p = objectOrigin + anim.Offset;
		int link = Big( p + 4 );
		var target = Resolve( groups, link );
		Require( target.Type == Dfob && Big( objectOrigin + link + 148 ) == anim.Offset && Big( p + 8 ) == 9 );
		int root = ReadRoot( Big( objectOrigin + link + 128 ), default ).Node;
		int Child( int node, int slot ) => Pointer( Pointer( node + 16 ) + 4 * slot );
		int body = Child( Child( root, 0 ), 0 );
		int count = freighter ? 1 : 3;
		Require( NodeInfo( body ) == (20,count) && (!freighter || target.Index == 93) );
		var motion = Chains( -5, anim.Offset, 48 ).Single();
		Require( motion.Tag == 0x61616e6d && motion.Frames == (freighter ? 25 : 37) );
		int clip = Payload( motion.Offset, 24 );
		float F( int at ) => BitConverter.Int32BitsToSingle( Big( at ) );
		var bones = new Rig.Joint[count];
		var angles = new Vector3[count][];
		var offsets = new Vector3[count][];
		foreach ( var track in ReadTracks( motion ) )
		{
			int node = ReadRoot( 0x1000000 | track.Node, default ).Node;
			int i = node == body ? 0 : node == Child( body, 0 ) ? 1 : node == Child( body, 1 ) ? 2 : -1;
			Require( i >= 0 && angles[i] == null );
			int descriptor = Payload( track.Offset, 116 );
			Require( F( descriptor + 64 ) == 5 );
			var model = meshes.BuildModel( $"{name}/flight{i}", DetailParts( Child( node, i == 0 ? count - 1 : 0 ) ) );
			bones[i] = new( i == 0 ? -1 : 0, default, Vector3.One, model );
			angles[i] = new Vector3[motion.Frames];
			offsets[i] = new Vector3[motion.Frames];
			for ( int j = 0; j < motion.Frames; j++ )
			{
				angles[i][j] = Keys( motion, track, j );
				float At( int field ) => Sample( motion, Big( descriptor + field ), j );
				offsets[i][j] = new Vector3( At( 92 ), At( 96 ), At( 100 ) ) * PcMeshes.Scale;
			}
		}
		Require( angles.All( x => x != null ) );
		var rig = new Rig( bones, default ) { Translations = new() };
		rig.Clips[Move.Idle] = angles;
		rig.Translations[Move.Idle] = offsets;
		return new( target.Index, rig, F( clip ), F( clip + 4 ), 5, F( Payload( Big( clip - 4 ), 20 ) + 12 ) );
	}
}

// Anim 0. 48ADF3 releases the paused clip once. 48ACD0 parks it at its last key.
public sealed class GallFlight : Component
{
	[Property] public EchoEncounter Encounter { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Started { get; private set; }
	LevelData.Flyby clip;
	GameObject[] joints;
	float frame, elapsed;
	SoundHandle motor;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		clip = EchoBase.Flight;
		if ( clip == null ) return;
		frame = clip.First;
		joints = clip.Rig.Attach( GameObject, true );
		Pose();
	}

	internal void Activate( int index )
	{
		if ( clip?.ObjectIndex == index && Networking.IsHost ) Started = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Started || clip == null || frame >= clip.Last || Networking.IsHost && !Encounter.CombatPlayer.IsValid() ) return;
		frame = MathF.Min( clip.Last, frame + Time.Delta * clip.Rate );
		Pose();
		if ( motor == null && elapsed == 0 )
		{
			var sound = SoundFile.Load( "mount://sote/sounds/falclp2.vsnd" );
			if ( sound != null && sound.IsValid )
				motor = Sound.Play( new SoundEvent { Sounds = [sound], MinDistance = 1000 * PcMeshes.Scale,
					Distance = 5000 * PcMeshes.Scale, DistanceAttenuation = true }, joints[0].WorldPosition );
		}
		elapsed += Time.Delta;
		if ( motor == null ) return;
		motor.Position = joints[0].WorldPosition;
		motor.Volume = MathF.Min( 1, .01f + 2 * elapsed );
		motor.Pitch = MathF.Min( 2, .01f + .1f * elapsed );
		if ( frame >= clip.Last ) motor.Stop();
	}

	void Pose()
	{
		float t = (frame - 1) / clip.Spacing;
		for ( int i = 0; i < joints.Length; i++ )
		{
			var keys = clip.Rig.Clips[LevelData.Move.Idle][i];
			joints[i].LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( keys, t ) );
			joints[i].LocalPosition = LevelData.Rig.Blend( clip.Rig.Translations[LevelData.Move.Idle][i], t );
		}
	}

	protected override void OnDestroy()
	{
		motor?.Stop();
		if ( joints != null && joints[0].IsValid() ) joints[0].Destroy();
		joints = null;
		clip = null;
	}
}
