using System;
using System.Globalization;

namespace Source1;

/// <summary>Source ambient_generic. The wave's cue points control actual looping.</summary>
[Hide]
public sealed class MapAmbientSound : Component, IMapInput
{
	[Property] public string Mount { get; set; }
	[Property] public string ContentRoot { get; set; }
	[Property] public string Message { get; set; }
	[Property] public GameObject Source { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Pitch { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public bool StartSilent { get; set; }
	[Property] public bool OneShot { get; set; }

	SoundEvent sound;
	SoundHandle handle;
	float gain;
	float fadeRate;

	protected override void OnStart()
	{
		if ( !StartSilent && !OneShot ) Play();
	}

	protected override void OnDisabled() => Stop();

	void Play()
	{
		if ( Application.IsHeadless || !Active || string.IsNullOrEmpty( Message ) ) return;
		if ( !OneShot && handle.IsValid() && handle.IsPlaying ) return;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not SourceGameMount mount ) return;

		if ( sound is null )
		{
			try
			{
				var definition = mount.AmbientSound( Message, ContentRoot, Radius, Volume, Pitch );
				if ( definition is null ) return;
				sound = SourceSoundEvents.Create( mount, definition, ContentRoot, ambient: definition.SoundLevel == 0 );
				gain = mount.SoundMix?.Gain( definition.Waves, definition.SoundLevel, definition.Channel ) ?? 1;
			}
			catch ( Exception e ) when ( e is IOException or InvalidOperationException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"Cannot play ambient sound '{Message}': {e.Message}" );
				return;
			}
		}

		Stop();
		handle = (Source.IsValid() ? Source : GameObject).PlaySound( sound );
	}

	void Stop()
	{
		fadeRate = 0;
		handle?.Stop();
		handle = null;
	}

	protected override void OnUpdate()
	{
		if ( fadeRate == 0 || !handle.IsValid() ) return;
		float target = fadeRate > 0 ? gain * Volume : 0;
		handle.Volume = handle.Volume.Approach( target, MathF.Abs( fadeRate ) * Time.Delta );
		if ( handle.Volume != target ) return;
		if ( fadeRate < 0 ) Stop();
		fadeRate = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void PlaySound() => Play();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void StopSound()
	{
		if ( !OneShot ) Stop();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void ToggleSound()
	{
		if ( !OneShot && handle.IsValid() && handle.IsPlaying ) Stop();
		else Play();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void SetVolume( float value )
	{
		if ( handle.IsValid() ) handle.Volume = gain * Math.Clamp( MathF.Round( value * 10 ), 0, 100 ) / 100;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void SetPitch( float value )
	{
		if ( handle.IsValid() ) handle.Pitch = Math.Clamp( MathF.Round( value ), 0, 255 ) / 100;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void FadeIn( float seconds )
	{
		if ( handle.IsValid() ) fadeRate = seconds > 0 ? gain / Math.Min( seconds, 100 ) : 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void FadeOut( float seconds )
	{
		if ( handle.IsValid() ) fadeRate = seconds > 0 ? -gain / Math.Min( seconds, 100 ) : 0;
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		var method = input.ToLowerInvariant() switch
		{
			"playsound" => nameof( PlaySound ),
			"stopsound" => nameof( StopSound ),
			"togglesound" => nameof( ToggleSound ),
			"volume" => nameof( SetVolume ),
			"pitch" => nameof( SetPitch ),
			"fadein" => nameof( FadeIn ),
			"fadeout" => nameof( FadeOut ),
			_ => null
		};
		if ( method is null ) return null;
		if ( method is nameof( PlaySound ) or nameof( StopSound ) or nameof( ToggleSound ) ) return this.Call( method );
		return float.TryParse( parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value )
			? this.Call( method, new Doo.LiteralExpression { LiteralValue = value } ) : null;
	}
}
