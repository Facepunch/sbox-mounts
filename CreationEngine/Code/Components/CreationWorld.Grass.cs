using Sandbox.Rendering;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>How far grass is seen, in inches.</summary>
	[Property, Group( "Distance" )] public float GrassDistance { get; set; } = 4000;

	/// <summary>
	/// Draws pieces of grass that have the same model, all at once.
	/// </summary>
	sealed class GrassBatch : SceneCustomObject
	{
		readonly Model model;
		readonly float period;
		readonly GpuBuffer<GpuInstanceTransform> instances;
		readonly GpuBuffer<GpuBuffer.IndirectDrawIndexedArguments> arguments;

		/// <summary>How far it's seen.</summary>
		public float Distance { get; set; }

		public GrassBatch( SceneWorld world, Model model, IReadOnlyList<int> indices, GrassPatch patch, Vector3 origin ) : base( world )
		{
			(this.model, period) = (model, patch.WavePeriod);
			var places = patch.Places;
			var bounds = BBox.FromPoints( places.Select( x => origin + x.Place.Position ) );
			Bounds = bounds.Grow( model.Bounds.Size.Length );

			instances = new GpuBuffer<GpuInstanceTransform>( places.Length, GpuBuffer.UsageFlags.Structured );
			instances.SetData( places.Select( x => ToInstance( x, origin ) ).ToArray() );

			// Each mesh has buffers of its own.
			var draws = indices.Select( x => new GpuBuffer.IndirectDrawIndexedArguments { IndexCount = (uint)x, InstanceCount = (uint)places.Length } ).ToArray();
			arguments = new GpuBuffer<GpuBuffer.IndirectDrawIndexedArguments>( draws.Length, GpuBuffer.UsageFlags.IndirectDrawArguments );
			arguments.SetData( draws );

			Flags.IsOpaque = true;
			Flags.IsTranslucent = false;
			Flags.CastShadows = false;
			Flags.WantsPrePass = true;
		}

		static GpuInstanceTransform ToInstance( GrassPlace place, Vector3 origin )
		{
			var instance = GpuInstanceTransform.From( place.Place.WithPosition( origin + place.Place.Position ) );
			uint level = (uint)Math.Clamp( place.Brightness * 255, 0, 255 );
			instance.Tint = level | level << 8 | level << 16;
			return instance;
		}

		public override void RenderSceneObject()
		{
			// Nothing else gives light probes to what's drawn by itself.
			Graphics.SetupLighting( this, Graphics.Attributes );
			Graphics.Attributes.Set( "WavePeriod", period );
			Graphics.Attributes.Set( "GrassDistance", Distance );
			Graphics.DrawModelInstancedIndirect( model, instances, arguments );
		}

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
				cell.Batches.Add( new GrassBatch( Scene.SceneWorld, model, indices, patch, cell.Root.WorldPosition ) { Distance = GrassDistance } );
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
		}
	}
}
