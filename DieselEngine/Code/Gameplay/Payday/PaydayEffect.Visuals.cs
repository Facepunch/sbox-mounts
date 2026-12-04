namespace Diesel;

public sealed partial class PaydayEffect
{
	sealed record ExtraView( XmlNode Visual, Component Component );
	public int LightCount => particles.Sum( p => p.Extras.Count( v => v.Component is PointLight ) );
	public int ModelCount => particles.Sum( p => p.Extras.Count( v => v.Component is ModelRenderer ) );
	public int TrailCount => particles.Sum( p => p.Extras.Count( v => v.Component is LineRenderer ) );
	public int TrailPointCount => particles.Sum( p => p.Trail.Count );

	void SpawnExtra( Particle p, XmlNode visual )
	{
		var mount = Sandbox.Mounting.Directory.Get( "payday" ) as PaydayMount;
		// Separate light cap: a billboard budget is far too generous for dynamic lights.
		if ( visual.Name == "light" && (LightCount + p.Extras.Count( v => v.Component is PointLight ) >= 8
			|| Scene.GetAllComponents<PaydayEffect>().Sum( e => e.LightCount ) + p.Extras.Count( v => v.Component is PointLight ) >= 32) ) return;
		var go = new GameObject( GameObject, false, $"PAYDAY particle {visual.Name}" ) { NetworkMode = NetworkMode.Never };
		Component component;
		if ( visual.Name == "light" )
		{
			var light = go.AddComponent<PointLight>();
			light.Shadows = visual.Attribute( "shadow_caster" ) == "true";
			if ( visual.Attribute( "specular" ) == "false" ) light.Contribution &= ~Light.LightContribution.Specular;
			component = light;
		}
		else if ( visual.Name == "model" )
		{
			var model = go.AddComponent<ModelRenderer>();
			model.Model = mount.EffectModel( visual );
			component = model;
		}
		else
		{
			var line = go.AddComponent<LineRenderer>();
			line.UseVectorPoints = true;
			line.VectorPoints = [];
			line.Face = visual.Attribute( "trail_type" ) == "normal_locked" ? SceneLineObject.FaceMode.Normal : SceneLineObject.FaceMode.Camera;
			line.AutoCalculateNormals = false;
			line.SplineInterpolation = Math.Clamp( (int)N( visual, "tesselation", 1 ), 1, 16 );
			line.SplineTension = N( visual, "curvature" );
			line.Lighting = false; line.CastShadows = false; line.Opaque = false;
			line.Additive = visual.Attribute( "blend_mode" ) is "add" or "add_no_alpha";
			var sprite = mount.EffectSprite( visual.Attribute( "texture" ), V( visual, "uv_offset" ), V( visual, "uv_size", Vector3.One ) );
			var material = Material.Load( "materials/default/default_line.vmat" ).CreateCopy();
			material.Set( "g_tColor", sprite.Animations[0].Frames[0].Texture );
			var texturing = TrailTextureConfig.Default;
			texturing.Material = material;
			texturing.WorldSpace = visual.Attribute( "tile_uv" ) == "true";
			texturing.UnitsPerTexture = 100 * Coordinates.Scale / Math.Max( .001f, N( visual, "tiles_per_meter", 1 ) );
			line.Texturing = texturing;
			component = line;
		}
		var view = new ExtraView( visual, component );
		p.Extras.Add( view ); RenderExtra( p, view, 0 ); go.Enabled = true;
	}

	void UpdateTrail( Particle p, XmlNode op )
	{
		int limit = Math.Clamp( (int)N( op, "size", 3 ), 2, 64 );
		p.TrailCredit = Math.Min( 4, p.TrailCredit + Math.Max( 0, N( op, "frequency", 1 ) ) * Time.Delta );
		if ( op.Attribute( "mode" ) == "frequency" && p.TrailCredit < 1 ) return;
		p.TrailCredit %= 1;
		p.Trail.Add( p.Position );
		if ( p.Trail.Count > limit ) p.Trail.RemoveRange( 0, p.Trail.Count - limit );
	}

	void RenderExtra( Particle p, ExtraView view, float atomAge )
	{
		var v = view.Visual;
		float time = v.Attribute( "per_particle_age" ) == "true" ? p.Age : atomAge;
		Vector3 Input( string name, Vector3 fallback ) => v.Attribute( name + "_input" ) == "keys"
			? C( v, name + "_keys", time, fallback ) : V( v, name, fallback );
		view.Component.WorldPosition = p.Position;
		view.Component.WorldRotation = p.Rotation;
		var color = Input( "color", new Vector3( 255 ) ) / 255;
		if ( view.Component is PointLight light )
		{
			light.Radius = Math.Clamp( Input( "far_range", new Vector3( 100 ) ).x * Coordinates.Scale, 0, 4096 );
			light.LightColor = new Color( color.x, color.y, color.z ) * Math.Clamp( Input( "multiplier", Vector3.One ).x, 0, 100 );
		}
		else if ( view.Component is LineRenderer line )
		{
			color *= C( v, "color_multiplier_keys", time, Vector3.One );
			float opacity = Input( "opacity", new Vector3( 255 ) ).x * C( v, "opacity_multiplier_keys", time, Vector3.One ).x;
			line.Color = new Color( color.x, color.y, color.z, Math.Clamp( opacity / 255, 0, 1 ) );
			line.Width = Math.Max( 0, Input( "width", Vector3.One ).x ) * Coordinates.Scale;
			line.VectorPoints.Clear();
			line.VectorPoints.AddRange( p.Trail );
			line.VectorPoints.Add( p.Position );
		}
	}
}
