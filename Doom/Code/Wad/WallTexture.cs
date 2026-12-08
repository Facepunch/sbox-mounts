using System;

namespace Doom.Wad;

/// <summary>Where one patch is placed inside a wall texture (its top-left corner).</summary>
public readonly record struct TexturePatch( short OriginX, short OriginY, string PatchName );

/// <summary>
/// A wall texture from TEXTURE1/TEXTURE2: a size and a list of patches stamped onto it in order,
/// later ones on top. It isn't stored as pixels; <see cref="Compose"/> builds them.
/// </summary>
public sealed class WallTexture
{
	internal WallTexture( string name, int width, int height, IReadOnlyList<TexturePatch> patches )
	{
		Name = name;
		Width = width;
		Height = height;
		Patches = patches;
	}

	public string Name { get; }

	public int Width { get; }

	public int Height { get; }

	public IReadOnlyList<TexturePatch> Patches { get; }

	public override string ToString() => $"{Name} ({Width}x{Height})";

	/// <summary>
	/// A column covered by a single patch is
	/// drawn straight from that patch, so the patch's Y origin is ignored. A column covered by
	/// several is composited, and a post that starts above the top is clipped by its length
	/// only, not its source, so it slides down (the classic composite bug some textures show).
	/// Anything no patch covers stays transparent.
	/// </summary>
	/// <param name="resolvePatch">Finds a patch by name. Null if missing.</param>
	public Picture Compose( Func<string, Patch> resolvePatch )
	{
		var picture = Picture.Masked( Width, Height );
		var coverage = new int[Width];
		var layers = new List<(Patch Patch, TexturePatch Place, int Left, int Right)>( Patches.Count );

		foreach ( var place in Patches )
		{
			if ( resolvePatch( place.PatchName ) is not { } patch )
			{
				Log.Trace( $"Doom: texture {Name} uses missing patch {place.PatchName}" );
				continue;
			}
			int left = Math.Max( 0, (int)place.OriginX );
			int right = Math.Min( Width, place.OriginX + patch.Width );
			layers.Add( (patch, place, left, right) );
			for ( int x = left; x < right; x++ ) coverage[x]++;
		}

		foreach ( var (patch, place, left, right) in layers )
			for ( int x = left; x < right; x++ )
				patch.DrawColumn( x - place.OriginX, x, coverage[x] == 1 ? 0 : place.OriginY, picture );

		return picture;
	}
}
