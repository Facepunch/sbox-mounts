using System;
using Sandbox;

namespace Prey.Apex;

/// <summary>
/// A part of an Apex whose corners move. Models can't do that: what's written to a mesh once there's a model of it is never seen.
/// So this has its corners on the graphics card itself. Main thread only, but for drawing.
/// </summary>
internal sealed class ApexFlesh : SceneCustomObject
{
	readonly Material material;
	readonly GpuBuffer<int> indices;

	/// <summary>Two of them, as the frame before may still be drawing the other.</summary>
	readonly GpuBuffer<ApexParts.Vertex>[] corners = new GpuBuffer<ApexParts.Vertex>[2];
	int which;

	/// <summary>Something else that's drawn from the same corners: its strands of gold.</summary>
	sealed class Strands : SceneCustomObject
	{
		readonly ApexFlesh over;
		readonly Material material;
		readonly GpuBuffer<int> indices;

		public Strands( SceneWorld world, ApexFlesh over, Material material, GpuBuffer<int> indices ) : base( world )
		{
			(this.over, this.material, this.indices) = (over, material, indices);
			RenderingEnabled = false;
			Flags.IsOpaque = true;
			Flags.IsTranslucent = false;
			Flags.CastShadows = false;
		}

		public override void RenderSceneObject() => Graphics.Draw( over.corners[over.which], indices, material, 0, 0, Attributes );
	}

	readonly Strands strands;
	readonly GpuBuffer<int> golden;

	/// <param name="light">Whether it's nothing but light, which is drawn over all that's solid.</param>
	/// <param name="threads">The triangles of its golden strands, and what those are made of. There may be none.</param>
	public ApexFlesh( SceneWorld world, Material material, Span<ApexParts.Vertex> vertices, int[] triangles, bool light = false, (int[] Triangles, Material Material) threads = default ) : base( world )
	{
		this.material = material;
		static GpuBuffer<int> Upload( int[] triangles )
		{
			var buffer = new GpuBuffer<int>( triangles.Length, GpuBuffer.UsageFlags.Index, "apex triangles" );
			buffer.SetData( triangles.AsSpan() );
			return buffer;
		}
		if ( triangles.Length > 0 )
			indices = Upload( triangles );
		for ( int i = 0; i < corners.Length; i++ )
		{
			corners[i] = new GpuBuffer<ApexParts.Vertex>( vertices.Length, GpuBuffer.UsageFlags.Vertex, "apex corners" );
			corners[i].SetData( vertices );
		}
		RenderingEnabled = false;
		Flags.IsOpaque = !light;
		Flags.IsTranslucent = light;
		Flags.CastShadows = false;
		if ( threads.Triangles is { Length: > 0 } )
			strands = new Strands( world, this, threads.Material, golden = Upload( threads.Triangles ) );
	}

	/// <summary>Whether it's seen, and where it is.</summary>
	public void Show( bool shows, Transform at )
	{
		RenderingEnabled = shows;
		Transform = at;
		if ( strands is not null )
			(strands.RenderingEnabled, strands.Transform) = (shows, at);
	}

	/// <summary>Has it be this from the next frame on.</summary>
	public void Write( Span<ApexParts.Vertex> vertices )
	{
		int other = 1 - which;
		corners[other].SetData( vertices );
		which = other;
	}

	public override void RenderSceneObject()
	{
		if ( indices is not null )
			Graphics.Draw( corners[which], indices, material, 0, 0, Attributes );
	}

	public void Remove()
	{
		strands?.Delete();
		Delete();
		indices?.Dispose();
		golden?.Dispose();
		foreach ( var one in corners )
			one.Dispose();
	}
}
