using Sandbox;
using System;
using System.Buffers.Binary;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record Departure( Model Hull, Vector3[] Origins, Vector3[] Angles, float Initial, float Rate, int ObjectIndex )
	{
		internal void Pose( GameObject ship, float frame )
		{
			ship.LocalPosition = Rig.Blend( Origins, frame );
			var v = Rig.Blend( Angles, frame );
			// 40641D uses order 2, 1, 0 from 4CA0B0.
			ship.LocalRotation = Rotation.FromYaw( v.z ) * Rotation.FromAxis( Vector3.Left, v.y ) *
				Rotation.FromAxis( Vector3.Forward, v.x );
		}
	}

	internal Departure ReadDeparture( PcPictures bank, PcMeshes meshes, string name )
	{
		var groups = ReadGroups();
		var anim = groups.Single( g => g.Type == 0x416e696d );
		Require( anim.Count == 1 && anim.Stride == 64 );
		int actor = Payload( anim.Offset, 60 );
		var link = Resolve( groups, Big( actor + 4 ) );
		Require( link == new ObjectId( Dfob, 33 ) && Big( actor + 8 ) == 5 && Big( actor + 32 ) == 1 );
		int obj = Payload( Big( actor + 4 ), 160 );
		Require( Big( obj + 148 ) == anim.Offset && Big( obj + 152 ) == 0 );
		int root = ReadRoot( Big( obj + 128 ), default ).Node;
		int motion = Payload( Big( actor + 52 ), 24 );
		int clip = Payload( Big( motion - 4 ), 24 );
		int track = Payload( Big( motion + 12 ), 36 );
		int node = ReadRoot( Big( track + 4 ), default ).Node;
		Require( Word( root + 12 ) == 1 && Pointer( Pointer( root + 16 ) ) == node &&
			Word( node + 12 ) == 1 && Big( track + 8 ) == 0 );
		int curve = Payload( Big( track - 4 ), 116 );
		float F( int p ) => BitConverter.Int32BitsToSingle( Big( p ) );
		int count = Big( clip + 16 );
		Require( count == 183 && F( clip + 8 ) == 0 && F( clip + 12 ) == count - 1 &&
			Big( clip + 20 ) == 0x10001 && F( motion ) == 1.75f && F( motion + 4 ) == 15 && F( motion + 8 ) == 1 );
		var positions = new Vector3[count];
		var rotations = new Vector3[count];
		int times = Payload( Big( curve + 64 ) - 4, count * 4 );
		Span<byte> data = stackalloc byte[count * 4];
		for ( int axis = 0; axis < 3; axis++ )
		{
			bank.ReadSeries( Big( curve + 92 + axis * 4 ), data );
			int angles = Payload( Big( curve + 68 + axis * 4 ) - 4, count * 4 );
			for ( int i = 0; i < count; i++ )
			{
				float value = BinaryPrimitives.ReadSingleLittleEndian( data[(4*i)..] );
				float degrees = F( angles + 4*i );
				Require( F( times + 4*i ) == i && float.IsFinite( value ) && float.IsFinite( degrees ) );
				positions[i][axis] = value * PcMeshes.Scale;
				// 4062FD takes the short arc across the signed yaw wrap.
				if ( i > 0 ) degrees += 360 * MathF.Round( (rotations[i-1][axis] - degrees) / 360 );
				rotations[i][axis] = degrees;
			}
		}
		Require( (Rig.Blend( positions, F( motion ) ) - Position( node + 56 ) * PcMeshes.Scale).Length < .002f );
		var parts = DetailParts( Pointer( Pointer( node + 16 ) ) );
		Require( parts.Count == 16 && parts[0].Record == 1058 && parts[15].Record == 1073 );
		return new( meshes.BuildModel( $"{name}/departure", parts ), positions, rotations, F( motion ), F( motion + 4 ), link.Index );
	}
}

public sealed partial class EchoControl
{
	partial void StartDeparture( int objectIndex, int animationIndex ) => Encounter.StartDeparture( objectIndex, animationIndex );
}

public sealed partial class EchoEncounter
{
	[Property] public GameObject Falcon { get; set; }
	bool departing, departed;
	float frame, pitch, volume;
	SoundHandle engineLoop, takeoff;

	internal void StartDeparture( int objectIndex, int animationIndex )
	{
		// 48ADF3 ignores a completed Anim, repeated Mst1 only clears pause.
		if ( departing || departed || !Falcon.IsValid() || animationIndex != 0 ||
			EchoBase.DepartureFor( Campaign ) is not {} flight || flight.ObjectIndex != objectIndex ) return;
		frame = flight.Initial;
		pitch = volume = .01f;
		departing = true;
		engineLoop = DepartureSound( "falclp2", 600 );
	}

	SoundHandle DepartureSound( string file, float distance )
	{
		var sound = SoundFile.Load( $"mount://sote/sounds/{file}.vsnd" );
		if ( sound == null || !sound.IsValid ) return null;
		return Sound.Play( new SoundEvent { Sounds = [sound], DistanceAttenuation = true,
			Distance = distance * PcMeshes.Scale }, Falcon.WorldPosition );
	}

	void AdvanceDeparture( float dt )
	{
		if ( !Falcon.IsValid() || EchoBase.DepartureFor( Campaign ) is not {} flight )
		{
			StopDeparture();
			return;
		}
		// 48AA37 samples the old gain and pitch before advancing them.
		float old = pitch;
		if ( engineLoop != null )
		{
			engineLoop.Position = Falcon.WorldPosition;
			engineLoop.Pitch = old * .25f;
			engineLoop.Volume = volume;
		}
		if ( pitch < 3 ) pitch += .3f * dt;
		if ( volume < 1 ) volume += 2 * dt;
		if ( old < 2.2f && pitch >= 2.2f )
		{
			takeoff = DepartureSound( "falcoff", 1000 );
			if ( takeoff != null ) takeoff.Pitch = .25f;
			Noise( Falcon.WorldPosition, (int)(volume * 10000) );
		}
		if ( old >= 2.5f ) { engineLoop?.Stop(); engineLoop = null; }
		// 405C40, 406060 and 48ACF4 clamp and retain the final pose.
		frame = Math.Min( frame + dt * flight.Rate, flight.Origins.Length - 1 );
		flight.Pose( Falcon, frame );
		if ( frame == flight.Origins.Length - 1 ) { departing = false; departed = true; }
	}

	void StopDeparture()
	{
		departing = false;
		engineLoop?.Stop();
		takeoff?.Stop();
		engineLoop = takeoff = null;
	}
}
