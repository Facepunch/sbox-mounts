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

	/// <summary>The gold that runs over it, which is drawn from the same corners after all that's solid.</summary>
	sealed class Shine : SceneCustomObject
	{
		readonly ApexFlesh over;
		readonly Material material;

		public Shine( SceneWorld world, ApexFlesh over, Material material ) : base( world )
		{
			(this.over, this.material) = (over, material);
			RenderingEnabled = false;
			Flags.IsOpaque = false;
			Flags.IsTranslucent = true;
			Flags.CastShadows = false;
		}

		public override void RenderSceneObject() => Graphics.Draw( over.corners[over.which], over.indices, material, 0, 0, Attributes );
	}

	readonly Shine shine;

	/// <param name="gold">What shines on it, or null for nothing.</param>
	public ApexFlesh( SceneWorld world, Material material, Span<ApexParts.Vertex> vertices, int[] triangles, Material gold = null ) : base( world )
	{
		this.material = material;
		indices = new GpuBuffer<int>( triangles.Length, GpuBuffer.UsageFlags.Index, "apex triangles" );
		indices.SetData( triangles.AsSpan() );
		for ( int i = 0; i < corners.Length; i++ )
		{
			corners[i] = new GpuBuffer<ApexParts.Vertex>( vertices.Length, GpuBuffer.UsageFlags.Vertex, "apex corners" );
			corners[i].SetData( vertices );
		}
		RenderingEnabled = false;
		Flags.IsOpaque = true;
		Flags.IsTranslucent = false;
		Flags.CastShadows = false;
		if ( gold is not null )
			shine = new Shine( world, this, gold );
	}

	/// <summary>Whether it's seen, where it is, and where the camera is.</summary>
	public void Show( bool shows, Transform at, Vector3 eye )
	{
		RenderingEnabled = shows;
		Transform = at;
		if ( shine is null )
			return;
		shine.RenderingEnabled = shows;
		// It looks the same from there, but is a little nearer, to be in front of what it's on
		const float nearer = 0.9985f;
		shine.Transform = new Transform( eye + (at.Position - eye) * nearer, at.Rotation, at.UniformScale * nearer );
	}

	/// <summary>Has it be this from the next frame on.</summary>
	public void Write( Span<ApexParts.Vertex> vertices )
	{
		int other = 1 - which;
		corners[other].SetData( vertices );
		which = other;
	}

	public override void RenderSceneObject() => Graphics.Draw( corners[which], indices, material, 0, 0, Attributes );

	public void Remove()
	{
		shine?.Delete();
		Delete();
		indices.Dispose();
		foreach ( var one in corners )
			one.Dispose();
	}
}
