using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Formats;

sealed class WorldFile
{
	readonly IResourceSource content;
	readonly KV root;
	public IEnumerable<string> EntityLumps => root.Items( "m_entityLumps" ).OfType<string>();
	public string[] Lightmaps { get; }
	public Vector2 LightmapUvScale { get; } = Vector2.One;

	public WorldFile( IResourceSource content, string path )
	{
		this.content = content;
		root = Read( path );
		var lighting = root.GetValueOrDefault( "m_worldLightingInfo" ) as KV;
		Lightmaps = lighting.Items( "m_lightMaps" ).OfType<string>().ToArray();
		if ( lighting.Items( "m_vLightmapUvScale" ) is [var x, var y, ..] )
			LightmapUvScale = new Vector2( Convert.ToSingle( x ), Convert.ToSingle( y ) );
	}

	KV Read( string path ) => CompiledResource.Read( content.ReadDependency( path ) ?? throw new FileNotFoundException( path ) ).ReadData();

	public readonly record struct Entity( Dictionary<uint, string> Values, object[] Connections );

	public (string Name, IEnumerable<Entity> Entities) ReadEntities( string path )
	{
		var lump = Read( path );
		return (lump.GetValueOrDefault( "m_name" ) as string, Entities());

		IEnumerable<Entity> Entities()
		{
			foreach ( var entry in lump.Items( "m_entityKeyValues" ).OfType<KV>() )
			{
				var connections = entry.GetValueOrDefault( "m_connections" ) as object[];
				if ( entry.GetValueOrDefault( "m_keyValuesData" ) is byte[] { Length: > 0 } bytes )
					yield return new Entity( EntityValues.Read( bytes ), connections );
				else if ( (entry.GetValueOrDefault( "keyValues3Data" ) ?? entry.GetValueOrDefault( "m_keyValues3Data" )) is KV values )
					yield return new Entity( EntityValues.Read( values ), connections );
			}
		}
	}

	// Process one node at a time. Large worlds don't need to retain every decoded node.
	public IEnumerable<SceneObject> Objects
	{
		get
		{
			foreach ( var node in root.Items( "m_worldNodes" ).OfType<KV>() )
			{
				var data = Read( ((string)node["m_worldNodePrefix"]).Replace( '\\', '/' ) + ".vwnod" );
				foreach ( var obj in data.Items( "m_sceneObjects" ).OfType<KV>() ) yield return new SceneObject( obj, false );
				foreach ( var obj in data.Items( "m_aggregateSceneObjects" ).OfType<KV>() ) yield return new SceneObject( obj, true );
			}
		}
	}

	[Flags]
	enum Flags : uint { Model = 8, BlockLight = 16, NoShadows = 32, Overlay = 0x2000 }

	static Flags ReadFlags( object value )
	{
		if ( value is not string text ) return (Flags)Convert.ToUInt32( value );
		if ( uint.TryParse( text, out var number ) ) return (Flags)number;

		Flags flags = 0;
		foreach ( var name in text.Split( ['|', ' ', ','], StringSplitOptions.RemoveEmptyEntries ) )
			flags |= name switch
			{
				"OBJECT_TYPE_MODEL" => Flags.Model,
				"OBJECT_TYPE_BLOCK_LIGHT" => Flags.BlockLight,
				"OBJECT_TYPE_NO_SHADOWS" => Flags.NoShadows,
				"OBJECT_TYPE_OVERLAY" => Flags.Overlay,
				_ => 0
			};
		return flags;
	}

	public readonly record struct Fragment( int DrawCall, Transform Transform, Color Tint, int LightProbeVolume );

	public sealed class SceneObject( KV data, bool aggregate )
	{
		readonly Flags flags = ReadFlags( data.GetValueOrDefault( aggregate ? "m_allFlags" : "m_nObjectTypeFlags" ) );
		public string Model => (data.GetValueOrDefault( "m_renderableModel" ) ?? data.GetValueOrDefault( "m_renderable" )) as string ?? "";
		public bool IsAggregate => aggregate;
		public bool IsModel => flags.HasFlag( Flags.Model );
		public bool BlockLight => flags.HasFlag( Flags.BlockLight );
		public bool NoShadows => flags.HasFlag( Flags.NoShadows );
		public bool Overlay => flags.HasFlag( Flags.Overlay );
		public int OverlayRenderOrder => Convert.ToInt32( data.GetValueOrDefault( "m_nOverlayRenderOrder" ) );
		public int LightProbeVolume => Probe( data );
		public string Skin => data.GetValueOrDefault( "m_skin" ) as string;
		public Transform Transform => ReadTransform( data.GetValueOrDefault( "m_vTransform" ) );
		public Color Tint => ReadTint( data );

		public ulong MeshGroups( ulong defaults )
		{
			var mask = data.GetValueOrDefault( "m_meshGroupMask" ) switch
			{
				null => ulong.MaxValue,
				long n => unchecked((ulong)n),
				int n => unchecked((ulong)n),
				var n => Convert.ToUInt64( n )
			};
			return mask is 0 or 0xD0D0D0D0D0D0D0D0 ? defaults : mask;
		}

		public IEnumerable<Fragment> Fragments
		{
			get
			{
				var transforms = data.Items( "m_fragmentTransforms" );
				int next = 0;
				foreach ( var mesh in data.Items( "m_aggregateMeshes" ).OfType<KV>() )
				{
					int draw = Convert.ToInt32( mesh.GetValueOrDefault( "m_nDrawDescriptorIndex" ) ?? mesh.GetValueOrDefault( "m_nDrawCallIndex" ) );
					var transform = Convert.ToBoolean( mesh.GetValueOrDefault( "m_bHasTransform" ) ) && next < transforms.Length
						? ReadTransform( transforms[next++] ) : Transform.Zero;
					yield return new Fragment( draw, transform, ReadTint( mesh ), Probe( mesh ) );
				}
			}
		}
	}

	static int Probe( KV data ) => unchecked((int)Convert.ToInt64( data.GetValueOrDefault( "m_nLightProbeVolumePrecomputedHandshake" ) ));

	static readonly float[] LinearChannels = Enumerable.Range( 0, 256 )
		.Select( value => value <= 10 ? value / (255f * 12.92f) : MathF.Pow( (value / 255f + 0.055f) / 1.055f, 2.4f ) ).ToArray();

	static Color ReadTint( KV data )
	{
		var values = data.Items( "m_vTintColor" );
		if ( values.Length < 3 ) return Color.White;
		var tint = new Color( Convert.ToSingle( values[0] ), Convert.ToSingle( values[1] ), Convert.ToSingle( values[2] ),
			values.Length == 3 ? 1 : Convert.ToSingle( values[3] ) );
		if ( values.Length == 3 && values[0] is uint or int or long or ulong )
			return new Color( LinearChannels[(byte)tint.r], LinearChannels[(byte)tint.g], LinearChannels[(byte)tint.b] );
		return tint == default ? Color.White : tint;
	}

	static Transform ReadTransform( object value )
	{
		if ( value is not object[] rows ) return Transform.Zero;
		if ( rows is [object[], object[], object[]] ) rows = rows.SelectMany( row => (object[])row ).ToArray();
		if ( rows.Length < 12 ) return Transform.Zero;
		Vector3 Column( int i ) => new( Convert.ToSingle( rows[i] ), Convert.ToSingle( rows[i + 4] ), Convert.ToSingle( rows[i + 8] ) );
		var x = Column( 0 );
		var y = Column( 1 );
		var z = Column( 2 );
		var scale = new Vector3( x.Length, y.Length, z.Length );
		if ( Vector3.Dot( Vector3.Cross( x, y ), z ) < 0 ) scale = scale.WithX( -scale.x );
		return new Transform( Column( 3 ), Rotation.LookAt( x / scale.x, z / scale.z ), scale );
	}
}
