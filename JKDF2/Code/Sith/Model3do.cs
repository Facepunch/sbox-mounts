using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Sith Engine 3x4 column-basis matrix matching OpenJKDF2 rdMatrix34.</summary>
public struct SithMatrix34
{
	public Vector3 RVec;
	public Vector3 LVec;
	public Vector3 UVec;
	public Vector3 Scale;

	public static readonly SithMatrix34 Identity = new()
	{
		RVec = new Vector3( 1f, 0f, 0f ),
		LVec = new Vector3( 0f, 1f, 0f ),
		UVec = new Vector3( 0f, 0f, 1f ),
		Scale = Vector3.Zero
	};

	public static SithMatrix34 Build( Vector3 pyrDegrees, Vector3 pos )
	{
		const float degToRad = MathF.PI / 180f;
		float xr = pyrDegrees.x * degToRad;
		float yr = pyrDegrees.y * degToRad;
		float zr = pyrDegrees.z * degToRad;

		float sx = MathF.Sin( xr ), cx = MathF.Cos( xr );
		float sy = MathF.Sin( yr ), cy = MathF.Cos( yr );
		float sz = MathF.Sin( zr ), cz = MathF.Cos( zr );

		return new SithMatrix34
		{
			RVec = new Vector3(
				-(sz * sy) * sx + (cz * cy),
				((sz * cy) * sx) + (cz * sy),
				-sz * cx ),
			LVec = new Vector3(
				-sy * cx,
				cy * cx,
				sx ),
			UVec = new Vector3(
				((cz * sy) * sx) + (sz * cy),
				-sx * (cy * cz) + (sy * sz),
				cz * cx ),
			Scale = pos
		};
	}

	public static SithMatrix34 Translate( Vector3 v )
	{
		var m = Identity;
		m.Scale = v;
		return m;
	}

	public static SithMatrix34 Multiply( in SithMatrix34 a, in SithMatrix34 b )
	{
		return new SithMatrix34
		{
			RVec = new Vector3(
				(a.UVec.x * b.RVec.z) + (b.RVec.y * a.LVec.x) + (b.RVec.x * a.RVec.x),
				(a.RVec.y * b.RVec.x) + (a.LVec.y * b.RVec.y) + (a.UVec.y * b.RVec.z),
				(a.RVec.z * b.RVec.x) + (a.UVec.z * b.RVec.z) + (a.LVec.z * b.RVec.y) ),
			LVec = new Vector3(
				(b.LVec.x * a.RVec.x) + (b.LVec.z * a.UVec.x) + (b.LVec.y * a.LVec.x),
				(b.LVec.z * a.UVec.y) + (b.LVec.y * a.LVec.y) + (b.LVec.x * a.RVec.y),
				(b.LVec.z * a.UVec.z) + (a.LVec.z * b.LVec.y) + (b.LVec.x * a.RVec.z) ),
			UVec = new Vector3(
				(b.UVec.x * a.RVec.x) + (b.UVec.y * a.LVec.x) + (b.UVec.z * a.UVec.x),
				(b.UVec.x * a.RVec.y) + (b.UVec.y * a.LVec.y) + (b.UVec.z * a.UVec.y),
				(b.UVec.x * a.RVec.z) + (b.UVec.y * a.LVec.z) + (b.UVec.z * a.UVec.z) ),
			Scale = new Vector3(
				(a.RVec.x * b.Scale.x) + (a.LVec.x * b.Scale.y) + (a.UVec.x * b.Scale.z) + a.Scale.x,
				(a.RVec.y * b.Scale.x) + (a.LVec.y * b.Scale.y) + (a.UVec.y * b.Scale.z) + a.Scale.y,
				(a.RVec.z * b.Scale.x) + (a.LVec.z * b.Scale.y) + (a.UVec.z * b.Scale.z) + a.Scale.z )
		};
	}

	public readonly Vector3 TransformPoint( Vector3 p )
	{
		return new Vector3(
			LVec.x * p.y + UVec.x * p.z + RVec.x * p.x + Scale.x,
			LVec.y * p.y + UVec.y * p.z + RVec.y * p.x + Scale.y,
			UVec.z * p.z + LVec.z * p.y + RVec.z * p.x + Scale.z );
	}

	public readonly Vector3 TransformDirection( Vector3 d )
	{
		return new Vector3(
			LVec.x * d.y + UVec.x * d.z + RVec.x * d.x,
			LVec.y * d.y + UVec.y * d.z + RVec.y * d.x,
			UVec.z * d.z + LVec.z * d.y + RVec.z * d.x );
	}
}

public sealed class Model3doFace
{
	public int MaterialIndex { get; init; }
	public uint Type { get; init; }
	public int GeometryMode { get; init; }
	public int LightingMode { get; init; }
	public int TextureMode { get; init; }
	public float ExtraLight { get; init; }
	public int[] VertexIndices { get; init; } = [];
	public int[] UvIndices { get; init; } = [];
	public Vector3 Normal { get; set; }
}

public sealed class Model3doMesh
{
	public string Name { get; init; } = string.Empty;
	public float Radius { get; init; }
	public int GeometryMode { get; init; }
	public int LightingMode { get; init; }
	public int TextureMode { get; init; }
	public Vector3[] Vertices { get; init; } = [];
	public float[] VertexIntensities { get; init; } = [];
	public Vector2[] TexCoords { get; init; } = [];
	public Vector3[] VertexNormals { get; init; } = [];
	public Model3doFace[] Faces { get; init; } = [];
}

public sealed class Model3doHierarchyNode
{
	public int Index { get; init; }
	public uint Flags { get; init; }
	public uint Type { get; init; }
	public int MeshIndex { get; init; }
	public int ParentIndex { get; init; }
	public int ChildIndex { get; init; }
	public int SiblingIndex { get; init; }
	public int NumChildren { get; init; }
	public Vector3 Position { get; init; }
	public Vector3 Rotation { get; init; }
	public Vector3 Pivot { get; init; }
	public string Name { get; init; } = string.Empty;
}

/// <summary>Parsed Sith Engine ASCII .3DO model.</summary>
public sealed class Model3do
{
	public string[] Materials { get; private set; } = [];
	public float Radius { get; private set; }
	public Vector3 InsertOffset { get; private set; }
	public List<Model3doMesh[]> GeoSets { get; } = [];
	public Model3doHierarchyNode[] HierarchyNodes { get; private set; } = [];

	public static Model3do Parse( byte[] data, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );

		var lines = new List<string>();
		using ( var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII ) )
		{
			while ( reader.ReadLine() is { } raw )
			{
				int commentIdx = raw.IndexOf( '#' );
				var clean = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
				if ( clean.Length > 0 )
					lines.Add( clean );
			}
		}

		var model = new Model3do();
		int cursor = 0;

		while ( cursor < lines.Count )
		{
			var line = lines[cursor++];
			if ( !line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var section = line["SECTION:".Length..].Trim().ToUpperInvariant();
			switch ( section )
			{
				case "HEADER":
					if ( cursor < lines.Count && lines[cursor].StartsWith( "3DO", StringComparison.OrdinalIgnoreCase ) )
						cursor++;
					break;

				case "MODELRESOURCE":
					model.Materials = ParseMaterials( lines, ref cursor );
					break;

				case "GEOMETRYDEF":
					model.ParseGeometryDef( lines, ref cursor );
					break;

				case "HIERARCHYDEF":
					model.HierarchyNodes = ParseHierarchy( lines, ref cursor );
					break;
			}
		}

		return model;
	}

	private static string[] ParseMaterials( List<string> lines, ref int cursor )
	{
		if ( cursor >= lines.Count )
			return [];

		var tokens = SplitTokens( lines[cursor] );
		if ( tokens.Length < 2 || !tokens[0].Equals( "MATERIALS", StringComparison.OrdinalIgnoreCase ) )
			return [];

		int count = ParseInt( tokens[1] );
		cursor++;

		var mats = new string[Math.Max( 0, count )];
		for ( int i = 0; i < count && cursor < lines.Count; i++ )
		{
			if ( lines[cursor].StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
				break;

			var row = SplitTokens( lines[cursor++] );
			if ( row.Length >= 2 )
				mats[i] = row[1];
		}

		return mats;
	}

	private void ParseGeometryDef( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count )
		{
			var line = lines[cursor];
			if ( line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
				break;

			var tokens = SplitTokens( line );
			cursor++;

			if ( tokens.Length == 0 )
				continue;

			if ( tokens[0].Equals( "RADIUS", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				Radius = ParseFloat( tokens[1] );
			}
			else if ( tokens[0].Equals( "INSERT", StringComparison.OrdinalIgnoreCase )
				&& tokens.Length >= 5
				&& tokens[1].Equals( "OFFSET", StringComparison.OrdinalIgnoreCase ) )
			{
				InsertOffset = new Vector3( ParseFloat( tokens[2] ), ParseFloat( tokens[3] ), ParseFloat( tokens[4] ) );
			}
			else if ( tokens[0].Equals( "GEOSETS", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				int geosetCount = ParseInt( tokens[1] );
				for ( int g = 0; g < geosetCount && cursor < lines.Count; g++ )
				{
					if ( lines[cursor].StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
						break;

					var gsTokens = SplitTokens( lines[cursor] );
					if ( gsTokens.Length >= 2 && gsTokens[0].Equals( "GEOSET", StringComparison.OrdinalIgnoreCase ) )
						cursor++;

					if ( cursor >= lines.Count )
						break;

					var meshHeader = SplitTokens( lines[cursor] );
					if ( meshHeader.Length < 2 || !meshHeader[0].Equals( "MESHES", StringComparison.OrdinalIgnoreCase ) )
						break;

					int meshCount = ParseInt( meshHeader[1] );
					cursor++;

					var meshes = new Model3doMesh[Math.Max( 0, meshCount )];
					for ( int m = 0; m < meshCount && cursor < lines.Count; m++ )
						meshes[m] = ParseMesh( lines, ref cursor );

					GeoSets.Add( meshes );
				}
			}
		}
	}

	private static Model3doMesh ParseMesh( List<string> lines, ref int cursor )
	{
		string name = string.Empty;
		float radius = 0f;
		int geoMode = 4;
		int lightMode = 3;
		int texMode = 1;
		Vector3[] verts = [];
		float[] vertIntensities = [];
		Vector2[] uvs = [];
		Vector3[] vNormals = [];
		Model3doFace[] faces = [];

		while ( cursor < lines.Count )
		{
			var line = lines[cursor];
			if ( line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) ||
				line.StartsWith( "GEOSET ", StringComparison.OrdinalIgnoreCase ) )
				break;

			var tokens = SplitTokens( line );
			if ( tokens.Length == 0 )
			{
				cursor++;
				continue;
			}

			if ( tokens[0].Equals( "MESH", StringComparison.OrdinalIgnoreCase ) )
			{
				// If we encounter the next MESH block after already reading NAME/FACES, stop here.
				if ( !string.IsNullOrEmpty( name ) || verts.Length > 0 || faces.Length > 0 )
					break;

				cursor++;
				continue;
			}

			cursor++;

			if ( tokens[0].Equals( "NAME", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				name = tokens[1];
			}
			else if ( tokens[0].Equals( "RADIUS", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				radius = ParseFloat( tokens[1] );
			}
			else if ( tokens[0].Equals( "GEOMETRYMODE", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				geoMode = ParseInt( tokens[1] );
			}
			else if ( tokens[0].Equals( "LIGHTINGMODE", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				lightMode = ParseInt( tokens[1] );
			}
			else if ( tokens[0].Equals( "TEXTUREMODE", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				texMode = ParseInt( tokens[1] );
			}
			else if ( tokens[0].Equals( "VERTICES", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				int count = Math.Max( 0, ParseInt( tokens[1] ) );
				verts = new Vector3[count];
				vertIntensities = new float[count];
				for ( int i = 0; i < count && cursor < lines.Count; i++ )
				{
					var row = SplitTokens( lines[cursor++] );
					if ( row.Length >= 5 )
					{
						verts[i] = new Vector3( ParseFloat( row[1] ), ParseFloat( row[2] ), ParseFloat( row[3] ) );
						vertIntensities[i] = ParseFloat( row[4] );
					}
				}
			}
			else if ( tokens[0].Equals( "TEXTURE", StringComparison.OrdinalIgnoreCase )
				&& tokens.Length >= 3
				&& tokens[1].Equals( "VERTICES", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( tokens[2] ) );
				uvs = new Vector2[count];
				for ( int i = 0; i < count && cursor < lines.Count; i++ )
				{
					var row = SplitTokens( lines[cursor++] );
					if ( row.Length >= 3 )
						uvs[i] = new Vector2( ParseFloat( row[1] ), ParseFloat( row[2] ) );
				}
			}
			else if ( tokens[0].Equals( "VERTEX", StringComparison.OrdinalIgnoreCase )
				&& tokens.Length >= 2
				&& tokens[1].Equals( "NORMALS", StringComparison.OrdinalIgnoreCase ) )
			{
				vNormals = new Vector3[verts.Length];
				for ( int i = 0; i < verts.Length && cursor < lines.Count; i++ )
				{
					var row = SplitTokens( lines[cursor++] );
					if ( row.Length >= 4 )
						vNormals[i] = new Vector3( ParseFloat( row[1] ), ParseFloat( row[2] ), ParseFloat( row[3] ) );
				}
			}
			else if ( tokens[0].Equals( "FACES", StringComparison.OrdinalIgnoreCase ) && tokens.Length >= 2 )
			{
				int count = Math.Max( 0, ParseInt( tokens[1] ) );
				faces = new Model3doFace[count];
				for ( int i = 0; i < count && cursor < lines.Count; i++ )
					faces[i] = ParseFace( lines[cursor++] );
			}
			else if ( tokens[0].Equals( "FACE", StringComparison.OrdinalIgnoreCase )
				&& tokens.Length >= 2
				&& tokens[1].Equals( "NORMALS", StringComparison.OrdinalIgnoreCase ) )
			{
				for ( int i = 0; i < faces.Length && cursor < lines.Count; i++ )
				{
					var row = SplitTokens( lines[cursor++] );
					if ( row.Length >= 4 && faces[i] is not null )
						faces[i].Normal = new Vector3( ParseFloat( row[1] ), ParseFloat( row[2] ), ParseFloat( row[3] ) );
				}
				break;
			}
		}

		return new Model3doMesh
		{
			Name = name,
			Radius = radius,
			GeometryMode = geoMode,
			LightingMode = lightMode,
			TextureMode = texMode,
			Vertices = verts,
			VertexIntensities = vertIntensities,
			TexCoords = uvs,
			VertexNormals = vNormals,
			Faces = faces
		};
	}

	private static Model3doFace ParseFace( string line )
	{
		// Format: idx: mat type_hex geo light tex extralight nverts v0, tv0 v1, tv1 ...
		// Note: whitespace may appear around commas (matching OpenJKDF2 strtok(0, " \t,")).
		var tokens = line.Split( [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries );
		if ( tokens.Length < 8 )
			return new Model3doFace();

		int matIdx = ParseInt( tokens[1] );
		uint faceType = ParseHex( tokens[2] );
		int geoMode = ParseInt( tokens[3] );
		int lightMode = ParseInt( tokens[4] );
		int texMode = ParseInt( tokens[5] );
		float extraLight = ParseFloat( tokens[6] );
		int nVerts = Math.Max( 0, ParseInt( tokens[7] ) );

		var vIdx = new int[nVerts];
		var tvIdx = new int[nVerts];
		int remaining = tokens.Length - 8;
		bool hasUvPairs = nVerts > 0 && remaining >= nVerts * 2;

		for ( int i = 0; i < nVerts; i++ )
		{
			if ( hasUvPairs )
			{
				vIdx[i] = ParseInt( tokens[8 + i * 2] );
				tvIdx[i] = ParseInt( tokens[8 + i * 2 + 1] );
			}
			else if ( 8 + i < tokens.Length )
			{
				vIdx[i] = ParseInt( tokens[8 + i] );
				tvIdx[i] = -1;
			}
			else
			{
				tvIdx[i] = -1;
			}
		}

		return new Model3doFace
		{
			MaterialIndex = matIdx,
			Type = faceType,
			GeometryMode = geoMode,
			LightingMode = lightMode,
			TextureMode = texMode,
			ExtraLight = extraLight,
			VertexIndices = vIdx,
			UvIndices = tvIdx
		};
	}

	private static Model3doHierarchyNode[] ParseHierarchy( List<string> lines, ref int cursor )
	{
		if ( cursor >= lines.Count )
			return [];

		// Expected: "HIERARCHY NODES <n>"
		var header = SplitTokens( lines[cursor] );
		if ( header.Length < 3 || !header[0].Equals( "HIERARCHY", StringComparison.OrdinalIgnoreCase ) )
			return [];

		int count = Math.Max( 0, ParseInt( header[2] ) );
		cursor++;

		var nodes = new Model3doHierarchyNode[count];
		for ( int i = 0; i < count && cursor < lines.Count; i++ )
		{
			var t = SplitTokens( lines[cursor++] );
			if ( t.Length < 18 )
				continue;

			nodes[i] = new Model3doHierarchyNode
			{
				Index = i,
				Flags = ParseHex( t[1] ),
				Type = ParseHex( t[2] ),
				MeshIndex = ParseInt( t[3] ),
				ParentIndex = ParseInt( t[4] ),
				ChildIndex = ParseInt( t[5] ),
				SiblingIndex = ParseInt( t[6] ),
				NumChildren = ParseInt( t[7] ),
				Position = new Vector3( ParseFloat( t[8] ), ParseFloat( t[9] ), ParseFloat( t[10] ) ),
				Rotation = new Vector3( ParseFloat( t[11] ), ParseFloat( t[12] ), ParseFloat( t[13] ) ),
				Pivot = new Vector3( ParseFloat( t[14] ), ParseFloat( t[15] ), ParseFloat( t[16] ) ),
				Name = t[17]
			};
		}

		return nodes;
	}

	/// <summary>
	/// Computes model-space transforms for each hierarchy node matching OpenJKDF2's rdThing_AccumulateMatrices.
	/// jointTransforms[i] is the un-pivoted bone origin; meshTransforms[i] includes node.Pivot for mesh vertices.
	/// </summary>
	public void ComputeHierarchyTransforms( out SithMatrix34[] jointTransforms, out SithMatrix34[] meshTransforms )
	{
		int count = HierarchyNodes.Length;
		jointTransforms = new SithMatrix34[count];
		meshTransforms = new SithMatrix34[count];

		var visited = new bool[count];
		for ( int i = 0; i < count; i++ )
			ResolveNode( i, visited, jointTransforms, meshTransforms );
	}

	private void ResolveNode( int index, bool[] visited, SithMatrix34[] jointTransforms, SithMatrix34[] meshTransforms )
	{
		if ( visited[index] )
			return;

		visited[index] = true;

		var node = HierarchyNodes[index];
		if ( node is null )
		{
			jointTransforms[index] = SithMatrix34.Identity;
			meshTransforms[index] = SithMatrix34.Identity;
			return;
		}

		var localJoint = SithMatrix34.Build( node.Rotation, node.Position );
		if ( node.ParentIndex >= 0 && node.ParentIndex < HierarchyNodes.Length && node.ParentIndex != index )
		{
			ResolveNode( node.ParentIndex, visited, jointTransforms, meshTransforms );
			jointTransforms[index] = SithMatrix34.Multiply( jointTransforms[node.ParentIndex], localJoint );
		}
		else
		{
			jointTransforms[index] = localJoint;
		}

		meshTransforms[index] = SithMatrix34.Multiply( jointTransforms[index], SithMatrix34.Translate( node.Pivot ) );
	}

	private static string[] SplitTokens( string line )
	{
		return line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
	}

	private static int ParseInt( string s )
	{
		return int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v ) ? v : 0;
	}

	private static uint ParseHex( string s )
	{
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			s = s[2..];

		return uint.TryParse( s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v ) ? v : 0u;
	}

	private static float ParseFloat( string s )
	{
		return float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v ) ? v : 0f;
	}
}
