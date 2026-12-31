using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class Ue4SoundCueLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing sound cue package {_package}" );
		var cue = UeSound.ParseCue( parsed );
		var sounds = new List<SoundFile>();
		foreach ( var wavePackage in cue.WavePackages )
		{
			var sound = SoundFile.Load( Host.SoundResourcePath( wavePackage ) );
			if ( sound != null ) sounds.Add( sound );
		}
		if ( sounds.Count == 0 ) throw new InvalidDataException( $"SoundCue {_package} resolved no playable waves" );
		return new SoundEvent
		{
			Sounds = sounds,
			SelectionMode = cue.UseRandom && sounds.Count > 1 ? SoundEvent.SoundSelectionMode.Random : default,
			Pitch = cue.Pitch,
			Volume = cue.Volume
		};
	}
}
