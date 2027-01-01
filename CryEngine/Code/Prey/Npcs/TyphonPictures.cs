using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Archives;
using Prey.Formats;
using Prey.Textures;

namespace Prey;

/// <summary>The game's own pictures of Typhon that aren't quite there: smears, ink that comes apart, strands in the wind.</summary>
internal static class TyphonPictures
{
	/// <summary>A sheet of pictures, how many there are across and down, and how many of those go by in a second.</summary>
	internal sealed record Sheet( string Path, int Across, int Down, float Rate );

	const string Folder = "Textures/ArkEffects/Characters/Aliens/";

	/// <summary>A Mimic, blurred by how fast it moved.</summary>
	public static readonly Sheet Smear = new( Folder + "Mimic/Body/mimicGlitch_dif.dds", 2, 2, 20 );

	/// <summary>Ink that flares up and tears.</summary>
	public static readonly Sheet Tear = new( Folder + "Shared/AlienDissolve_b_dif.dds", 8, 4, 34 );

	/// <summary>Strands that trail off a Phantom.</summary>
	public static readonly Sheet Wind = new( Folder + "Phantom/Body/EdgeWind_01_diff.dds", 4, 2, 18 );

	static readonly Dictionary<Sheet, Texture[]> pictures = new();
	static readonly Dictionary<Sheet, Sprite> films = new();
	static readonly Dictionary<Sheet, Task> reading = new();

	/// <summary>Each picture of a sheet, or none until they've been read.</summary>
	public static Texture[] Of( Sheet sheet ) => pictures.TryGetValue( sheet, out var made ) && made.All( x => x.IsValid() ) ? made : Array.Empty<Texture>();

	/// <summary>The whole sheet, one after the other. Null until it has been read.</summary>
	public static Sprite Film( Sheet sheet )
	{
		var made = Of( sheet );
		if ( made.Length == 0 )
			return null;
		if ( !films.TryGetValue( sheet, out var film ) || film is null )
			films[sheet] = film = Sprite.FromTextures( made, sheet.Rate );
		return film;
	}

	/// <summary>Has them all read, once.</summary>
	public static async Task Load( PreyGameMount host )
	{
		foreach ( var sheet in new[] { Smear, Tear, Wind } )
		{
			if ( Of( sheet ).Length > 0 )
				continue;
			if ( !reading.TryGetValue( sheet, out var task ) || task.IsCompleted )
				reading[sheet] = task = Load( host, sheet );
			await task;
		}
	}

	static async Task Load( PreyGameMount host, Sheet sheet )
	{
		var cut = await GameTask.RunInThreadAsync( () => Cut( host.Files, sheet ) );
		await GameTask.MainThread();
		if ( cut is null )
			return;
		films.Remove( sheet );
		pictures[sheet] = cut.Select( ( x, i ) => Texture.Create( x.Width, x.Height ).WithName( $"mount://{PreyGameMount.Id}/{sheet.Path}/{i}.vtex" ).WithData( x.Data ).Finish() ).ToArray();
	}

	static (int Width, int Height, byte[] Data)[] Cut( GameFiles files, Sheet sheet )
	{
		if ( DdsFile.Read( files.Read, sheet.Path, 1024 ) is not { } file || Pixels.From( file )?.Clear( file ) is not { } whole )
			return null;
		// Only their shapes matter. They're coloured as they're shown
		for ( int i = 0; i < whole.Data.Length; i += 4 )
			whole.Data[i] = whole.Data[i + 1] = whole.Data[i + 2] = 255;

		// Sprites take a picture's first size for all of it, so there's only the one
		int width = whole.Width / sheet.Across, height = whole.Height / sheet.Down;
		var result = new (int, int, byte[])[sheet.Across * sheet.Down];
		for ( int i = 0; i < result.Length; i++ )
		{
			var data = whole.Cut( i % sheet.Across * width, i / sheet.Across * height, width, height ).Data;
			// Some go on over the edge, which mustn't be seen
			for ( int y = 0, at = 3; y < height; y++ )
			{
				for ( int x = 0; x < width; x++, at += 4 )
					data[at] = (byte)(data[at] * Edge( x, width ) * Edge( y, height ));
			}
			result[i] = (width, height, data);
		}
		return result;
	}

	/// <summary>Fades out over the outermost tenth.</summary>
	static float Edge( int at, int size ) => MathX.Clamp( MathF.Min( at, size - 1 - at ) / (size * 0.1f), 0, 1 );
}
