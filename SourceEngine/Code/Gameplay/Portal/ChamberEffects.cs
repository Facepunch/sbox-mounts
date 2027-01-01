using System;

namespace Source1.Portals;

[Hide]
public sealed class ChamberSound : Component, IMapInput
{
	[Property] public string Cue { get; set; }
	[Property] public string SourceName { get; set; }
	[Property] public bool StartPlaying { get; set; }
	[Property] public bool Everywhere { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Pitch { get; set; }

	SoundHandle _sound;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		float.TryParse( parameter, System.Globalization.CultureInfo.InvariantCulture, out var value );
		return input.ToLowerInvariant() switch
		{
			"playsound" => this.Call( nameof( Play ) ),
			"stopsound" or "fadeout" => this.Call( nameof( Stop ), new Doo.LiteralExpression { LiteralValue = value } ),
			"volume" => this.Call( nameof( SetVolume ), new Doo.LiteralExpression { LiteralValue = value } ),
			_ => null
		};
	}

	protected override void OnStart()
	{
		if ( StartPlaying && Networking.IsHost ) Play();
	}

	public void Play() => StartSound();
	public void Stop( float fade ) => EndSound( fade );
	public void SetVolume( float value ) => ChangeVolume( Math.Clamp( value * 0.1f, 0, 1 ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void StartSound()
	{
		if ( Application.IsDedicatedServer || Sounds.Sound( Cue, "portal" ) is not { } sound ) return;
		_sound?.Stop();
		var source = string.IsNullOrEmpty( SourceName ) ? null : Scene.Directory.FindByName( SourceName ).FirstOrDefault();
		_sound = (source ?? GameObject).PlaySound( sound );
		if ( !_sound.IsValid() ) return;
		if ( Everywhere ) _sound.ListenLocal = true;
		_sound.Volume *= Volume;
		_sound.Pitch *= Pitch;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void EndSound( float fade ) => _sound?.Stop( fade );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ChangeVolume( float value )
	{
		Volume = value;
		if ( _sound.IsValid() ) _sound.Volume = value;
	}

	protected override void OnDisabled() => _sound?.Stop();
}
