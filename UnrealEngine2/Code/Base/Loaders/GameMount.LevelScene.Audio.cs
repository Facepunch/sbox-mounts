using Sandbox;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	internal struct AmbientSettings
	{
		public int Sample;
		public float Radius;
		public byte Volume, Pitch;

		public void Read( ExportReader reader, PropertyTag tag )
		{
			switch ( tag.Name )
			{
				case "AmbientSound": Sample = reader.ReadIndex(); break;
				case "SoundRadius": Radius = reader.ReadSingle(); break;
				case "SoundVolume": Volume = reader.ReadByte(); break;
				case "SoundPitch": Pitch = reader.ReadByte(); break;
			}
		}
	}

	AmbientSettings ambientDefaults;
	internal AmbientSettings ActorSoundDefaults { get; private set; }

	void ReadAmbientDefaults( Stream stream, UnrealPackage package )
	{
		ambientDefaults = default;
		foreach ( var name in new[] { "Actor", "Keypoint", "AmbientSound" } )
		{
			foreach ( var export in package.Exports )
			{
				if ( export.Class != 0 || package.Names[export.Object.Name] != name ) continue;
				using var reader = new ExportReader( stream, package, export );
				reader.SeekClassDefaults();
				while ( reader.ReadTag( out var tag ) )
				{
					ambientDefaults.Read( reader, tag );
					stream.Position = tag.End;
				}
				if ( name == "Actor" ) ActorSoundDefaults = ambientDefaults;
				break;
			}
		}
	}

	// OpenAL uses inverse distance clamped at the authored radius. Retail culls at 100 radii.
	internal const float AmbientMaxRadius = 100;
	internal static readonly Curve AmbientFalloff = CreateAmbientFalloff();

	static Curve CreateAmbientFalloff()
	{
		var curve = new Curve();
		curve.AddPoint( 0, 1 );
		for ( int radius = 1; radius < AmbientMaxRadius; radius *= 2 )
			curve.AddPoint( radius / AmbientMaxRadius, 1 / (1 + 0.9f * (radius - 1)) );
		curve.AddPoint( 1, 0 );
		return curve;
	}

	sealed partial class LevelScene
	{
		void AddAmbientSound( Stream stream, UnrealPackage.Export actor, GameObject world, string owner, byte skyZone )
		{
			var settings = Host.ambientDefaults;
			var placed = new UnrealPlacedActor( stream, package, actor, readExtra: (r, t) => settings.Read( r, t ) );
			if ( settings.Sample == 0 || settings.Radius <= 0 || settings.Volume == 0 || (skyZone != 0 && placed.Zone == skyZone) ) return;
			var sample = Host.AssetUri( package, "sounds", package.ObjectPath( settings.Sample, owner ), "vsnd" );
			var sound = GameResource.Load<SoundEvent>( $"{sample}/ambient.sound" );
			if ( sound is null ) return;
			var obj = new GameObject( world, true, package.Names[actor.Object.Name] );
			obj.LocalPosition = ToEngine( placed.Location ) * Host.UnitsToInches;
			var point = obj.AddComponent<SoundPointComponent>( false );
			point.SoundEvent = sound;
			point.SoundOverride = true;
			point.Volume = settings.Volume / 255f;
			point.Pitch = settings.Pitch / 64f;
			point.DistanceAttenuationOverride = point.DistanceAttenuation = true;
			point.Distance = settings.Radius * AmbientMaxRadius * Host.UnitsToInches;
			point.Falloff = AmbientFalloff;
			point.Enabled = true;
		}
	}
}
