using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	internal float ReadSampleDuration( string path )
	{
		return ReadSoundDuration( $"mount://{Ident}/sounds/{path}.vsnd" );
	}

	internal float ReadSoundDuration( string uri ) => GetByPath( uri ) is Sample sample ? sample.ReadDuration() : 0;

	sealed class Sample( string file, UnrealPackage package, UnrealPackage.Export export, bool loop = false ) : ResourceLoader<GameMount>
	{
		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			if ( !loop && name.Equals( "ambient.sound", System.StringComparison.OrdinalIgnoreCase ) )
			{
				type = ResourceType.GameResource;
				return new AmbientLoop( Path );
			}
			type = ResourceType.Sound;
			return !loop && name.Equals( "loop.vsnd", System.StringComparison.OrdinalIgnoreCase ) ? new Sample( file, package, export, true ) : null;
		}

		protected override object Load()
		{
			using var stream = Host.files.OpenRead( file );
			var wave = UnrealSound.Read( stream, package, export );
			stream.Position = wave.Offset;
			var data = new byte[wave.Length];
			stream.ReadExactly( data );
			if ( wave.IsPcm )
				return SoundFile.FromPcm( Path, data, new SoundFile.PcmOptions { Channels = wave.Channels, Rate = wave.Rate, Bits = wave.Bits, Loop = loop } );

			return SoundFile.FromWav( Path, data, new SoundFile.LoadOptions { Loop = loop } );
		}

		internal float ReadDuration()
		{
			using var stream = Host.files.OpenRead( file );
			return UnrealSound.Read( stream, package, export ).Duration;
		}
	}

	sealed class AmbientLoop( string sample ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var sound = new SoundEvent { Pitch = 1, Volume = 1 };
			if ( !Application.IsHeadless ) sound.Sounds = [SoundFile.Load( $"{sample}/loop.vsnd" )];
			return sound;
		}
	}

	sealed class Music( string file ) : ResourceLoader<GameMount>
	{
		protected override object Load() => SoundFile.FromOgg( Path, Host.files.ReadAllBytes( file ) );
	}
}
