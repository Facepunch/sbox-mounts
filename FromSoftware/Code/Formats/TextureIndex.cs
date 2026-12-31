using System;

namespace FromSoftware;

static class TextureIndex
{
	/// <summary>Finds every texture in a TPF, or in the TPFs inside a BND3.</summary>
	public static List<Tpf.Entry> Read( ArchiveData data )
	{
		var textures = new List<Tpf.Entry>();

		if ( Tpf.IsTpf( data ) )
		{
			textures.AddRange( Tpf.Read( data, 0, data.Length ) );
		}
		else
		{
			foreach ( var file in Bnd3.Read( data ).OrderBy( x => x.Offset ) )
			{
				if ( file.Name.EndsWith( ".tpf", StringComparison.OrdinalIgnoreCase ) )
					textures.AddRange( Tpf.Read( data, file.Offset, file.Size ) );
			}
		}

		textures.RemoveAll( x => x.Size == 0 );
		return textures;
	}
}
