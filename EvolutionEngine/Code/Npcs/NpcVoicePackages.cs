using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The game keeps recordings of speech apart, in packages for each language.</summary>
internal sealed class NpcVoicePackages : IDisposable
{
	/// <summary>The languages that the game has speech in. The others only have texts.</summary>
	static readonly string[] Languages = ["en", "zh"];

	readonly CachePackage _headers, _bodies, _details;

	/// <param name="open">Gives null for a package that is not installed.</param>
	public NpcVoicePackages( Func<string, CachePackage> open )
	{
		foreach ( var language in Languages )
		{
			try
			{
				_headers = open( $"H.Misc_{language}" );
				_bodies = open( $"B.Misc_{language}" );
				_details = open( $"F.Misc_{language}" );
			}
			catch ( InvalidDataException e )
			{
				Log.Warning( $"Speech in {language} can't be read: {e.Message}" );
				_details = null;
			}
			if ( _headers is not null && _bodies is not null && _details is not null ) return;
			Dispose();
			_headers = _bodies = _details = null;
		}
	}

	public bool Contains( string path ) => _headers?.Contains( path ) == true;

	public byte[] ReadHeader( string path ) => _headers.Read( path );

	public SoundFile Load( WarframeMount mount, string path )
		=> SoundLoader.Make( mount, SoundData.Read( _headers.Read( path ), _bodies.Read( path ), _details.Read( path ) ), $"mount://{mount.Ident}{path}.voice.vsnd" );

	public void Dispose()
	{
		_headers?.Dispose();
		_bodies?.Dispose();
		_details?.Dispose();
	}
}
