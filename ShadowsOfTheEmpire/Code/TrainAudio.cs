using Sandbox;

namespace ShadowsOfTheEmpire;

// Mounted scenes clone components. Only a live scene owns playback handles.
// The registered loaders retain the source data and the engine owns SoundFiles.
public sealed class TrainAudio : Component
{
	SoundHandle music, train;

	static SoundHandle StartLoop( string path )
	{
		var file = SoundFile.Load( $"mount://sote/{path}.vsnd" );
		if ( file == null || !file.IsValid )
		{
			Log.Warning( $"Missing Ord Mantell audio: {path}" );
			return null;
		}
		var handle = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
		if ( handle != null ) handle.ListenLocal = true;
		return handle;
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor ) return;
		music = StartLoop( "music/track07" );
		// 4203C6 requests looping sound 70 on channel 7, pan 64.
		// 46F8FB multiplies the file rate by 4 * pitch (.0625).
		train = StartLoop( "sounds/trainlp" );
		if ( train != null )
		{
			train.Pitch = .25f;
			train.Volume = .3f + .7f * (27000f / 32700f);
		}
	}

	protected override void OnDisabled()
	{
		train?.Stop();
		music?.Stop();
		train = music = null;
	}
}
