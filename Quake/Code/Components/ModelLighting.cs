using System;

namespace Quake;

[Hide]
public sealed class ModelLighting : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	[Property] public BBox Bounds { get; set; }
	[Property] public Vector3Int Grid { get; set; }
	public readonly record struct Sample( int Probe, byte Style, byte Red, byte Green, byte Blue );

	public sealed class ProbeData : BlobData
	{
		public byte[] Samples { get; set; } = [];
		public Sample[] Layers { get; set; } = [];

		public override void Serialize( ref Writer writer )
		{
			writer.Stream.WriteArray( Samples );
			writer.Stream.WriteArray( Layers );
		}

		public override void Deserialize( ref Reader reader )
		{
			Samples = reader.Stream.ReadArray<byte>();
			Layers = reader.Stream.ReadArray<Sample>();
		}
	}

	[Property, Hide] public ProbeData Probes { get; set; } = new();
	private byte[] colors;
	private int lastTick = -1;
	private uint lastOverrides;
	private bool animated;
	private LightLevels levels;
	private int lastRevision;

	private Texture texture;
	private GameObject helper;

	protected override void OnStart()
	{
		if ( Grid.x is < 1 or > 48 || Grid.y is < 1 or > 48 || Grid.z is < 1 or > 48 ) return;
		int count = Grid.x * Grid.y * Grid.z;
		if ( Probes.Samples?.Length != count * 3 ) return;

		colors = new byte[count * 8 * 6];
		for ( int i = 0; i < count; ++i )
		{
			for ( int c = 0; c < 3; ++c ) BitConverter.TryWriteBytes( colors.AsSpan( i * 8 + c * 2 ), (Half)(Probes.Samples[i * 3 + c] / 128f) );
			BitConverter.TryWriteBytes( colors.AsSpan( i * 8 + 6 ), (Half)1 );
		}
		for ( int face = 1; face < 6; ++face )
			Array.Copy( colors, 0, colors, face * count * 8, count * 8 );
		animated = Probes.Layers?.Any( sample => sample.Style < LightStyles.Patterns.Length ) == true;
		levels = GetComponent<LightLevels>();
		UpdateStyles();
		texture = Texture.CreateVolume( Grid.x, Grid.y, Grid.z * 6, ImageFormat.RGBA16161616F ).WithData( colors ).Finish();
		if ( Probes.Layers is not { Length: > 0 } ) colors = null;
		helper = new GameObject( GameObject, false, "Baked model lighting" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
		var volume = helper.AddComponent<LightProbeVolume>();
		volume.Bounds = Bounds;
		volume.Texture = texture;
		helper.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( texture is not null && colors is not null ) UpdateStyles();
	}

	private void UpdateStyles()
	{
		if ( Probes.Layers is not { Length: > 0 } ) return;
		int tick = animated ? (int)(Time.Now * 10) : 0;
		uint overrides = Scene.RenderAttributes.GetUInt( "QuakeLightOverrides" );
		int revision = levels.IsValid() ? levels.Revision : 0;
		if ( tick == lastTick && overrides == lastOverrides && revision == lastRevision ) return;
		lastRevision = revision;
		lastTick = tick;
		lastOverrides = overrides;

		Span<float> weights = stackalloc float[256];
		weights.Fill( 1 );
		for ( int i = 1; i < LightStyles.Patterns.Length; i++ )
		{
			var pattern = LightStyles.Patterns[i];
			weights[i] = (pattern[tick % pattern.Length] - 'a') / 12f;
		}
		uint off = overrides ^ 0x80000000u;
		for ( int i = 0; i < 32; i++ ) weights[32 + i] = (off & (1u << i)) == 0 ? 1 : 0;
		if ( levels.IsValid() )
			for ( uint mask = levels.Mask; mask != 0; mask &= mask - 1 )
			{
				int i = System.Numerics.BitOperations.TrailingZeroCount( mask );
				weights[32 + i] = levels.Weight( i );
			}

		bool changed = false;
		int faceBytes = colors.Length / 6;
		for ( int i = 0; i < Probes.Layers.Length; )
		{
			int probe = Probes.Layers[i].Probe;
			var sum = new Vector3( Probes.Samples[probe * 3], Probes.Samples[probe * 3 + 1], Probes.Samples[probe * 3 + 2] );
			do
			{
				var sample = Probes.Layers[i++];
				sum += new Vector3( sample.Red, sample.Green, sample.Blue ) * weights[sample.Style];
			} while ( i < Probes.Layers.Length && Probes.Layers[i].Probe == probe );
			var pixel = colors.AsSpan( probe * 8, 6 );
			Half r = (Half)(sum.x / 128f), g = (Half)(sum.y / 128f), b = (Half)(sum.z / 128f);
			if ( BitConverter.ToHalf( pixel ) == r && BitConverter.ToHalf( pixel[2..] ) == g && BitConverter.ToHalf( pixel[4..] ) == b ) continue;
			BitConverter.TryWriteBytes( pixel, r );
			BitConverter.TryWriteBytes( pixel[2..], g );
			BitConverter.TryWriteBytes( pixel[4..], b );
			for ( int face = 1; face < 6; ++face )
				pixel.CopyTo( colors.AsSpan( face * faceBytes + probe * 8 ) );
			changed = true;
		}
		if ( changed && texture is not null )
			texture.Update3D( colors, 0, 0, 0, Grid.x, Grid.y, Grid.z * 6 );
	}

	protected override void OnDestroy()
	{
		helper?.Destroy();
		texture?.Dispose();
	}
}
