namespace IdTech3.jedi;

/// <summary>Plays the supported visual primitives from the installed game's EFX files.</summary>
public static class JediEffectPlayer
{
	public static readonly string[] SupportedKinds = ["particle", "orientedparticle", "line", "tail", "electricity", "cylinder", "light", "decal", "fxrunner"];

	public static GameObject Play( Scene scene, string name, Vector3 position, Vector3 forward, Vector3? traceEnd = null, int depth = 0 )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( name ) || depth > 3 )
			return null;
		if ( Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount || !mount.IsMounted )
			return null;
		var effect = mount.LoadEffect( name );
		if ( effect == null || scene.GetAllComponents<JediEffectPrimitive>().Count() >= 1536 )
			return null;
		using var scope = scene.Push();
		var root = new GameObject( false, "EFX " + name );
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.WorldTransform = new Transform( position, Rotation.LookAt( forward.Length > .1f ? forward.Normal : Vector3.Up ) );
		float lifetime = .05f;
		int budget = Math.Max( 0, 1536 - scene.GetAllComponents<JediEffectPrimitive>().Count() );
		foreach ( var node in effect.Primitives.Take( 64 ) )
		{
			if ( !SupportedKinds.Contains( node.Kind ) )
				continue;
			int count = Math.Clamp( (int)MathF.Round( node.Sample( "count", 1 ) ), 0, Math.Min( budget, 64 ) );
			for ( int i = 0; i < count; i++ )
			{
				var go = new GameObject( root, false, node.Kind + " " + node.Get( "name" ).FirstOrDefault() );
				var primitive = go.AddComponent<JediEffectPrimitive>();
				primitive.Initialize( mount, node, root.WorldTransform, traceEnd, depth );
				lifetime = Math.Max( lifetime, primitive.TotalLifetime );
				go.Enabled = true;
				primitive.SampleAt( 0 );
				budget--;
			}
		}
		root.AddComponent<JediWeaponEffectLifetime>().Lifetime = Math.Min( lifetime + .05f, 12 );
		root.Enabled = true;
		return root;
	}
}

[Hide]
public sealed class JediEffectPrimitive : Component
{
	public string Kind => node?.Kind;
	public string ShaderName
	{
		get; private set;
	}
	public float TotalLifetime => delay + life;
	public float Life => life;
	public float Delay => delay;
	public JediProjectile Projectile
	{
		get; set;
	}
	private float maxBackward = float.PositiveInfinity;
	private Vector3 ClampToLaunch( Vector3 position )
	{
		float along = (position - basis.Position).Dot( basis.Rotation.Forward );
		return position + basis.Rotation.Forward * Math.Max( 0, -maxBackward - along );
	}
	private JediEffectNode node;
	private Transform basis;
	private Vector3 origin, endpoint, velocity, acceleration;
	private float life, delay, sizeStart, sizeEnd, alphaStart, alphaEnd, lengthStart, lengthEnd, angle, spin;
	private Vector3 rgbStart, rgbEnd;
	private ModelRenderer billboard;
	private SpriteRenderer cameraSprite;
	private Sprite animation;
	private JediAcademyMount mount;
	public int FrameIndex
	{
		get; private set;
	}
	public int FrameCount => animation?.Animations[0].Frames.Count ?? 0;
	private LineRenderer line;
	private PointLight light;
	private Decal decal;
	private float radiusStart, radiusEnd;
	private TimeSince elapsed;
	private bool triggered;
	private int depth;
	private Vector3? traceEnd;

	public void Initialize( JediAcademyMount mount, JediEffectNode definition, Transform transform, Vector3? end, int nesting )
	{
		node = definition;
		this.mount = mount;
		basis = transform;
		traceEnd = end;
		depth = nesting;
		life = Math.Clamp( node.Sample( "life", node.Kind == "decal" ? 5000 : 50 ) / 1000f, .002f, 10 );
		delay = Math.Clamp( node.Sample( "delay" ) / 1000f, 0, 2 );
		origin = basis.PointToWorld( node.Vector( "origin" ) );
		endpoint = basis.PointToWorld( node.Vector( "origin2" ) );
		velocity = basis.Rotation * node.Vector( "velocity" );
		acceleration = basis.Rotation * node.Vector( "acceleration" ) + Vector3.Up * node.Sample( "gravity" );
		var size = node.Curve( "size" ) ?? node.Curve( "width" );
		sizeStart = size?.Sample( "start", 1 ) ?? 1;
		sizeEnd = size?.Sample( "end", sizeStart ) ?? sizeStart;
		var alpha = node.Curve( "alpha" );
		alphaStart = alpha?.Sample( "start", 1 ) ?? 1;
		alphaEnd = alpha?.Sample( "end", alphaStart ) ?? alphaStart;
		var rgb = node.Curve( "rgb" );
		rgbStart = rgb?.Vector( "start", Vector3.One ) ?? Vector3.One;
		rgbEnd = rgb?.Vector( "end", rgbStart ) ?? rgbStart;
		lengthStart = node.Curve( "length" )?.Sample( "start", 8 ) ?? 8;
		lengthEnd = node.Curve( "length" )?.Sample( "end", lengthStart ) ?? lengthStart;
		angle = node.Sample( "rotation" );
		spin = node.Sample( "rotationdelta" );
		radiusStart = node.Curve( "size2" )?.Sample( "start", sizeStart ) ?? sizeStart;
		radiusEnd = node.Curve( "size2" )?.Sample( "end", radiusStart ) ?? radiusStart;
		var shaders = node.Get( "shaders" ).Concat( node.Get( "shader" ) ).ToArray();
		ShaderName = shaders.Length > 0 ? shaders[Game.Random.Int( 0, shaders.Length - 1 )] : null;
		WorldPosition = origin;
		if ( node.Kind == "light" )
		{
			light = GameObject.AddComponent<PointLight>();
			light.Shadows = false;
		}
		else if ( node.Kind is "line" or "tail" or "electricity" or "cylinder" )
		{
			line = GameObject.AddComponent<LineRenderer>();
			line.UseVectorPoints = true;
			line.Face = SceneLineObject.FaceMode.Camera;
			line.Opaque = false;
			line.Lighting = false;
			line.CastShadows = false;
			if ( ShaderName != null )
				line.Texturing = line.Texturing with
				{
					Material = mount.NativeLineMaterial( ShaderName ),
					WorldSpace = false
				};
			line.Additive = ShaderName == null || mount.DescribeMaterial( ShaderName ).Blend is 2 or 3;
		}
		else if ( node.Kind == "decal" && ShaderName != null )
		{
			decal = GameObject.AddComponent<Decal>();
			decal.Decals = [new DecalDefinition { ColorTexture = mount.EffectDecalTexture( ShaderName ), Width = 2, Height = 2 }];
			decal.Scale = Math.Max( sizeStart, .5f );
			decal.Depth = 4;
			decal.Transient = true;
			WorldRotation = Rotation.LookAt( -basis.Rotation.Forward );
			WorldPosition += basis.Rotation.Forward * .1f;
		}
		else if ( node.Kind != "fxrunner" && ShaderName != null )
		{
			animation = mount.LoadEffectSprite( ShaderName );
			if ( animation != null && node.Kind != "particle" )
			{
				billboard = GameObject.AddComponent<ModelRenderer>();
				billboard.Model = mount.EffectQuad();
				billboard.MaterialOverride = mount.EffectMaterial( ShaderName, animation.Animations[0].Frames[0].Texture, 0 );
			}

		}
		elapsed = 0;
	}

	public void SampleAt( float seconds )
	{
		if ( node == null )
			return;
		float age = seconds - delay;
		bool visible = age >= 0 && age <= life;
		if ( billboard.IsValid() )
			billboard.Enabled = visible && node.Kind != "particle";
		if ( cameraSprite.IsValid() )
			cameraSprite.Enabled = visible;
		if ( line.IsValid() )
			line.Enabled = visible;
		if ( light.IsValid() )
			light.Enabled = visible;
		if ( decal.IsValid() )
			decal.Enabled = visible;
		if ( !visible )
			return;
		if ( node.Kind == "fxrunner" && !triggered )
		{
			triggered = true;
			var names = node.Get( "playfx" );
			if ( names.Length > 0 )
				JediEffectPlayer.Play( Scene, names[Game.Random.Int( 0, names.Length - 1 )], origin, basis.Rotation.Forward, depth: depth + 1 );
		}
		float t = Math.Clamp( age / life, 0, 1 );
		float size = sizeStart + (sizeEnd - sizeStart) * t;
		float alpha = Math.Clamp( alphaStart + (alphaEnd - alphaStart) * t, 0, 1 );
		var rgb = Vector3.Lerp( rgbStart, rgbEnd, t );
		// Raven fades additive art through RGB; useAlpha preserves RGB and fades alpha.
		bool useAlpha = node.Get( "flags" ).Any( s => s.Equals( "useAlpha", StringComparison.OrdinalIgnoreCase ) );
		var tintRgb = useAlpha ? rgb : rgb * alpha;
		var tint = new Vector4( tintRgb.x, tintRgb.y, tintRgb.z, useAlpha ? alpha : 1 );
		var color = new Color( rgb.x, rgb.y, rgb.z, alpha );
		var position = origin + velocity * age + acceleration * (.5f * age * age);
		position = ClampToLaunch( position );
		WorldPosition = position;
		if ( billboard.IsValid() && node.Kind != "particle" )
		{
			var camera = Scene.Camera;
			WorldRotation = node.Kind is "orientedparticle" or "decal" ? basis.Rotation * Rotation.FromRoll( angle + spin * age )
				: camera.IsValid() ? Rotation.LookAt( (camera.WorldPosition - position).Normal, camera.WorldRotation.Up ) * Rotation.FromRoll( angle + spin * age ) : basis.Rotation;
			WorldScale = new Vector3( 1, Math.Max( size, .01f ), Math.Max( size, .01f ) );
			if ( node.Kind == "decal" )
				WorldPosition += basis.Rotation.Forward * .1f;
			var frames = animation.Animations[0];
			FrameIndex = Math.Clamp( (int)(age * frames.FrameRate), 0, frames.Frames.Count - 1 );
			billboard.MaterialOverride = mount.EffectMaterial( ShaderName, frames.Frames[FrameIndex].Texture, FrameIndex );
			billboard.Attributes.Set( "JkaEffectTint", tint );
		}
		if ( node.Kind == "particle" && animation != null )
		{
			if ( !cameraSprite.IsValid() )
			{
				cameraSprite = GameObject.AddComponent<SpriteRenderer>();
				cameraSprite.Sprite = mount.NativeEffectSprite( ShaderName );
				cameraSprite.PlaybackSpeed = 0;
				cameraSprite.Billboard = SpriteRenderer.BillboardMode.Always;
				cameraSprite.Lighting = false;
				cameraSprite.Shadows = false;
				cameraSprite.Opaque = false;
				cameraSprite.Additive = mount.DescribeMaterial( ShaderName ).Blend is 2 or 3;
			}
			if ( billboard.IsValid() )
				billboard.Enabled = false;
			WorldRotation = Rotation.FromRoll( angle + spin * age );
			WorldScale = Vector3.One;
			cameraSprite.Size = new Vector2( Math.Max( size, .01f ) * 2 );
			cameraSprite.Color = new Color( tint.x, tint.y, tint.z, tint.w );
			FrameIndex = Math.Clamp( (int)(age * animation.Animations[0].FrameRate), 0, animation.Animations[0].Frames.Count - 1 );
			cameraSprite.CurrentFrameIndex = FrameIndex;
		}
		if ( light.IsValid() )
		{
			light.Radius = Math.Max( size, 1 );
			light.LightColor = color * alpha;
		}
		if ( line.IsValid() )
		{
			// The native line shader reads vertex colour. Match the EFX choice of RGB or alpha fade.
			line.Color = line.Additive ? new Color( tint.x, tint.y, tint.z, tint.w ) : color;
			line.Width = Math.Max( size * 2, .01f );
			var end = endpoint + velocity * age + acceleration * (.5f * age * age);
			if ( node.Get( "spawnflags" ).Any( s => s.Equals( "org2fromtrace", StringComparison.OrdinalIgnoreCase ) ) && traceEnd.HasValue )
				end = traceEnd.Value;
			if ( node.Kind == "tail" )
				end = position - (velocity.Length > 1 ? velocity.Normal : basis.Rotation.Forward) * (lengthStart + (lengthEnd - lengthStart) * t);
			if ( node.Kind == "cylinder" )
			{
				float radius = radiusStart + (radiusEnd - radiusStart) * t;
				line.VectorPoints = Enumerable.Range( 0, 25 ).Select( i => position + basis.Rotation * new Vector3( 0, MathF.Cos( i * MathF.PI / 12 ), MathF.Sin( i * MathF.PI / 12 ) ) * radius ).ToList();
			}
			else
				// Native line compute geometry takes world points; its camera is also in world space.
				line.VectorPoints = [position, ClampToLaunch( end )];
		}
	}

	public void FollowProjectile()
	{
		if ( Projectile.IsValid() )
		{
			var next = new Transform( Projectile.WorldPosition, Rotation.LookAt( Projectile.Velocity.Length > 1 ? Projectile.Velocity.Normal : basis.Rotation.Forward ) );
			origin = next.PointToWorld( basis.PointToLocal( origin ) );
			endpoint = next.PointToWorld( basis.PointToLocal( endpoint ) );
			basis = next;
			maxBackward = Math.Max( 0, (next.Position - Projectile.LaunchPosition).Dot( next.Rotation.Forward ) );
			SampleAt( delay );
			return;
		}
	}

	protected override void OnUpdate()
	{
		if ( Projectile.IsValid() )
		{
			FollowProjectile();
			return;
		}
		SampleAt( elapsed );
		if ( elapsed > TotalLifetime )
			GameObject.Destroy();
	}
}
