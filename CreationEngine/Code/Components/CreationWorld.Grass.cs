using Sandbox.Rendering;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>How far grass is seen, in inches.</summary>
	[Property, Group( "Distance" )] public float GrassDistance { get; set; } = 4000;

	/// <summary>The ambient light on what faces up, in linear space.</summary>
	internal Vector3 Ambient { get; set; }

	/// <summary>
	/// Draws pieces of grass that have the same model, all at once.
	/// </summary>
	sealed class GrassBatch : SceneCustomObject
	{
		readonly Model model;
		readonly GpuBuffer<GpuInstanceTransform> instances;
		readonly GpuBuffer<GpuBuffer.IndirectDrawIndexedArguments> arguments;

		public GrassBatch( SceneWorld world, Model model, IReadOnlyList<int> indices, float period, Transform[] places, Vector3 origin ) : base( world )
		{
			this.model = model;
			var bounds = BBox.FromPoints( places.Select( x => origin + x.Position ) );
			Bounds = bounds.Grow( model.Bounds.Size.Length );

			instances = new GpuBuffer<GpuInstanceTransform>( places.Length, GpuBuffer.UsageFlags.Structured );
			instances.SetData( places.Select( x => GpuInstanceTransform.From( x.WithPosition( origin + x.Position ) ) ).ToArray() );

			// Each mesh has buffers of its own.
			var draws = indices.Select( x => new GpuBuffer.IndirectDrawIndexedArguments { IndexCount = (uint)x, InstanceCount = (uint)places.Length } ).ToArray();
			arguments = new GpuBuffer<GpuBuffer.IndirectDrawIndexedArguments>( draws.Length, GpuBuffer.UsageFlags.IndirectDrawArguments );
			arguments.SetData( draws );

			Flags.IsOpaque = true;
			Flags.IsTranslucent = false;
			Flags.CastShadows = false;
			Flags.WantsPrePass = true;
			Attributes.Set( "WavePeriod", period );
		}

		public float Distance
		{
			set => Attributes.Set( "GrassDistance", value );
		}

		public Vector3 Ambient
		{
			set => Attributes.Set( "GrassAmbient", value );
		}

		public override void RenderSceneObject() => Graphics.DrawModelInstancedIndirect( model, instances, arguments, 0, 0, Attributes );

		public void Remove()
		{
			Delete();
			instances.Dispose();
			arguments.Dispose();
		}
	}

	void AddGrass( LoadedCell cell )
	{
		if ( Application.IsDedicatedServer || !Graphics.IsAvailable )
			return;

		foreach ( var patch in cell.Grass )
		{
			if ( host.LoadModel( patch.Model ) is { MeshCount: > 0 } model && host.IndexCounts( patch.Model ) is { Count: > 0 } indices )
				cell.Batches.Add( new GrassBatch( Scene.SceneWorld, model, indices, patch.WavePeriod, patch.Places, cell.Root.WorldPosition ) { Distance = GrassDistance } );
		}
		cell.Grass = [];
	}

	static void RemoveGrass( LoadedCell cell )
	{
		foreach ( var batch in cell.Batches )
			batch.Remove();
		cell.Batches.Clear();
	}

	/// <summary>Grass that's too far away to see isn't drawn.</summary>
	void UpdateGrass()
	{
		if ( Camera is not { } camera )
			return;

		foreach ( var batch in cells.Values.SelectMany( x => x.Batches ) )
		{
			batch.RenderingEnabled = batch.Bounds.ClosestPoint( camera.WorldPosition ).Distance( camera.WorldPosition ) < GrassDistance;
			batch.Distance = GrassDistance;
			batch.Ambient = Ambient;
		}
	}
}
