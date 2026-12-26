namespace Unity;

/// <summary>A particle system, simulated and drawn by <see cref="UnityParticleSystem"/> as its renderer on the same object says.</summary>
partial class MapLoader
{
	void AddParticles( SceneNode node, ObjectRef component, GameObject owner )
	{
		var rendererRef = node.Component( ClassId.ParticleSystemRenderer );
		if ( rendererRef.IsNull || !component.File.Fields.HasParticleLayout ) return;
		ParticleSystemData data;
		ParticleRendererData renderer;
		try
		{
			data = ParticleSystemData.Read( component ); // checked here, so a bad record is reported once, at load
			renderer = ParticleRendererData.Read( rendererRef );
		}
		catch ( InvalidDataException e ) { Log.Warning( $"{node}: {e.Message}" ); return; }
		// Meshes (4) aren't drawn yet, and none (5) draws nothing.
		if ( !renderer.IsEnabled || renderer.RenderMode is 4 or 5 ) return;
		var materialRef = renderer.Materials.FirstOrDefault( m => !m.IsNull );
		if ( materialRef.IsNull ) return;
		var look = Host.ParticleLook( new MaterialData( materialRef.Open() ) );

		var system = Place( node, owner, node.Name ).AddComponent<UnityParticleSystem>( false );
		system.Data = Convert.ToBase64String( component.Open().RemainingData );
		system.Texture = Host.LoadTexture( look.Texture );
		system.TextureLinear = system.Texture is not null && TextureData.IsGammaEncoded( look.Texture ) == false;
		system.Tint = look.Tint;
		system.Blend = look.Blend;
		system.Fogged = look.Fog;
		system.Scale = ScaleOf( data.ScalingMode == 1 ? node.Local : node.World );
		system.PlayOnStart = !Host.IsEventEffect( node );
		system.SoftDistance = look.SoftDistance;
		system.RenderMode = renderer.RenderMode;
		system.Alignment = renderer.Alignment;
		system.SortMode = renderer.SortMode;
		system.LengthScale = renderer.LengthScale;
		system.VelocityScale = renderer.VelocityScale;
		system.MinParticleSize = renderer.MinParticleSize;
		system.MaxParticleSize = renderer.MaxParticleSize;
		system.Pivot = renderer.Pivot;
		system.Flip = renderer.Flip;
		system.Enabled = true;
	}

	/// <summary>A matrix's scale. One flattened along an axis keeps the others', as a flat system's particles still show.</summary>
	static Vector3 ScaleOf( System.Numerics.Matrix4x4 m )
	{
		m.TryDecompose( out var placed );
		return placed.Scale != Vector3.Zero ? placed.Scale : new(
			new Vector3( m.M11, m.M12, m.M13 ).Length, new Vector3( m.M21, m.M22, m.M23 ).Length, new Vector3( m.M31, m.M32, m.M33 ).Length );
	}
}
