using System;
using System.Collections.Generic;
using Sandbox;

namespace Prey.Effects;

/// <summary>A corner of a particle, as the shader takes it.</summary>
internal struct EffectCorner
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Color( 0 )] public Vector4 Color;

	/// <summary>The light it gives, and how much it takes of what's around it.</summary>
	[VertexLayout.Color( 1 )] public Vector4 Glow;

	/// <summary>Across and down its picture, how much of the next one there is, and how it differs from others.</summary>
	[VertexLayout.TexCoord( 0 )] public Vector4 Where;

	/// <summary>From how dark on it's seen, over how much, and which two pictures.</summary>
	[VertexLayout.TexCoord( 1 )] public Vector4 Clip;

	/// <summary>What goes for all with the same look. It's with each corner, as numbers set for one draw end up in others.</summary>
	[VertexLayout.TexCoord( 2 )] public Vector4 Kind;
	[VertexLayout.TexCoord( 3 )] public Vector4 Bending;
}

/// <summary>Draws the particles of everything that goes on at one creature or place.</summary>
internal sealed class EffectDrawing : SceneCustomObject
{
	const int Most = 6000;

	sealed class Batch
	{
		public EffectLook Look;
		public EffectCorner[] Corners = new EffectCorner[64];
		public int Count;
	}

	readonly record struct Part( EffectLook Look, int From, int Count );

	/// <summary>Two squares after another, for all that there are.</summary>
	static GpuBuffer<int> squares;

	readonly Material material;
	readonly List<Batch> batches = new();
	readonly GpuBuffer<EffectCorner>[] corners = new GpuBuffer<EffectCorner>[3];
	EffectCorner[] all = new EffectCorner[256];
	readonly List<Part> filling = new();
	Part[] parts = Array.Empty<Part>();
	int which;

	/// <summary>Whether what bends the light is seen. That takes a picture of what's behind it.</summary>
	public bool Bends { get; set; }

	public EffectDrawing( SceneWorld world, Material material ) : base( world )
	{
		this.material = material;
		RenderingEnabled = false;
		Flags.IsOpaque = false;
		Flags.IsTranslucent = true;
		Flags.CastShadows = false;
	}

	public void Begin()
	{
		foreach ( var batch in batches )
			batch.Count = 0;
	}

	public void Add( EffectLook look, in EffectCorner a, in EffectCorner b, in EffectCorner c, in EffectCorner d )
	{
		Batch into = null;
		foreach ( var batch in batches )
		{
			if ( batch.Look == look )
			{
				into = batch;
				break;
			}
		}
		if ( into is null )
			batches.Add( into = new Batch { Look = look } );
		if ( into.Count + 4 > into.Corners.Length )
			Array.Resize( ref into.Corners, into.Corners.Length * 2 );
		into.Corners[into.Count++] = a;
		into.Corners[into.Count++] = b;
		into.Corners[into.Count++] = c;
		into.Corners[into.Count++] = d;
	}

	/// <summary>That's all for now: this is what's drawn from here on.</summary>
	public void Finish()
	{
		// First what bends the light, then smoke, and what shines last
		filling.Clear();
		int total = 0;
		for ( int pass = 0; pass < 3; pass++ )
		{
			foreach ( var batch in batches )
			{
				if ( batch.Count == 0 || (batch.Look.Refracts ? 0 : batch.Look.Additive ? 2 : 1) != pass || total + batch.Count > Most * 4 )
					continue;
				if ( total + batch.Count > all.Length )
					Array.Resize( ref all, Math.Max( all.Length * 2, total + batch.Count ) );
				Array.Copy( batch.Corners, 0, all, total, batch.Count );
				filling.Add( new Part( batch.Look, total, batch.Count ) );
				total += batch.Count;
			}
		}
		if ( total == 0 )
		{
			parts = Array.Empty<Part>();
			RenderingEnabled = false;
			return;
		}

		// The frames before may still be drawing the others
		int other = (which + 1) % corners.Length;
		if ( corners[other] is null || corners[other].ElementCount < total )
		{
			corners[other]?.Dispose();
			int room = 256;
			while ( room < total )
				room *= 2;
			corners[other] = new GpuBuffer<EffectCorner>( room, GpuBuffer.UsageFlags.Vertex, "prey particles" );
		}
		corners[other].SetData( all.AsSpan( 0, total ) );

		var low = all[0].Position;
		var high = low;
		for ( int i = 1; i < total; i++ )
		{
			low = Vector3.Min( low, all[i].Position );
			high = Vector3.Max( high, all[i].Position );
		}
		Transform = new Transform( (low + high) * 0.5f );
		Bounds = new BBox( low - 4, high + 4 );
		which = other;
		parts = filling.ToArray();
				RenderingEnabled = true;
	}

	static GpuBuffer<int> Squares
	{
		get
		{
			if ( squares is null || !squares.IsValid() )
			{
				var data = new int[Most * 6];
				for ( int i = 0; i < Most; i++ )
				{
					(data[i * 6], data[i * 6 + 1], data[i * 6 + 2]) = (i * 4, i * 4 + 1, i * 4 + 2);
					(data[i * 6 + 3], data[i * 6 + 4], data[i * 6 + 5]) = (i * 4, i * 4 + 2, i * 4 + 3);
				}
				squares = new GpuBuffer<int>( data.Length, GpuBuffer.UsageFlags.Index, "prey squares" );
				squares.SetData( data.AsSpan() );
			}
			return squares;
		}
	}

	public override void RenderSceneObject()
	{
		// None of it is solid, and there's nothing to take a picture of yet where only depth is drawn
		if ( corners[which] is not { } from || Graphics.LayerType is SceneLayerType.DepthPrepass or SceneLayerType.Shadow )
			return;
		Texture behind = null;
		foreach ( var part in parts )
		{
			if ( part.Look.Refracts )
			{
				if ( !Bends )
					continue;
				// The copy that comes with asking for one ahead of time is black in places
				if ( behind is null )
				{
					Graphics.GrabFrameTexture( "FrameBufferCopyTexture", part.Look.Attributes );
					behind = part.Look.Attributes.GetTexture( "FrameBufferCopyTexture" );
				}
				else
				{
					part.Look.Attributes.Set( "FrameBufferCopyTexture", behind );
				}
			}
			Graphics.Draw( from, Squares, material, part.From / 4 * 6, part.Count / 4 * 6, part.Look.Attributes );
		}
	}

	public void Remove()
	{
		Delete();
		foreach ( var one in corners )
			one?.Dispose();
	}
}
