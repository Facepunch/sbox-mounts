using System;
using System.Globalization;
using System.IO;

namespace Source1.Vtmb;

partial class MapLoader
{
	private readonly Dictionary<string, Model> _propModels = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<int, Model> _brushModels = [];

	/// <summary>Brush entities that are volumes, portals or hints rather than geometry; they are neither drawn nor solid.</summary>
	private static bool IsVolumeBrush( string className ) => className.StartsWith( "trigger_", StringComparison.Ordinal ) || className is
		"func_areaportal" or "func_areaportalwindow" or "func_occluder" or "func_viscluster" or "func_precipitation" or "func_particle"
		or "func_dustmotes" or "func_dustcloud" or "func_smokevolume" or "func_ladder" or "func_clip_vphysics" or "func_buyzone"
		or "func_bomb_target" or "func_hostage_rescue" or "func_nav_blocker";

	/// <summary>Brush entities whose <c>angles</c> are not a placement: walls keep their compiled orientation.</summary>
	private static bool IgnoresAngles( MapEntity entity ) => entity.ClassName.ToLowerInvariant() switch
	{
		"func_wall" or "func_wall_toggle" or "func_illusionary" or "func_conveyor" or "func_lod" => true,
		// SetMovedir turns these entities' angles into their move direction and zeroes them.
		"func_door" or "func_button" or "func_movelinear" => true,
		"func_breakable" => string.IsNullOrWhiteSpace( entity.Get( "parentname" ) ),
		_ => false
	};

	private void BuildEntities( BspFile bsp, GameObject root )
	{
		var props = new GameObject( true, "props" ) { Parent = root, IsStatic = true };
		foreach ( var prop in bsp.StaticProps )
			if ( bsp.IsSkyboxProp( prop ) == skybox )
				SpawnStaticProp( props, prop, prop.Solid != 0, shadows: (prop.Flags & 0x10) == 0, region: bsp.PropRegion( prop ) );

		// Detail props stay out of the 3D skybox: built there at its scale, la_malkavian_2's grass (placed around the
		// sky_camera itself) towered over the middle of the map, where retail draws none.
		if ( bsp.DetailProps.Length > 0 && !skybox )
		{
			var detail = new GameObject( true, "detail props" ) { Parent = root, IsStatic = true };
			foreach ( var prop in bsp.DetailProps )
				if ( bsp.IsSkyboxProp( prop ) == skybox )
					SpawnStaticProp( detail, prop, false, shadows: false, region: bsp.PropRegion( prop ) );
		}

		var entities = new GameObject( true, "entities" ) { Parent = root };
		var encounterTriggers = new List<(MapEntity Entity, int Model)>();
		var hiddenNpcs = new List<NpcSpawn>();
		foreach ( var entity in bsp.Entities )
		{
			try
			{
				var className = entity.ClassName.ToLowerInvariant();
				if ( className == "worldspawn" )
					continue;
				var origin = entity.Vector( "origin" );
				var model = entity.Get( "model" );
				// Brush entities often have no origin key; classify them by where their geometry is.
				var position = origin;
				var brushIndex = 0;
				var hasBrush = model is not null && model.StartsWith( '*' )
					&& int.TryParse( model.AsSpan( 1 ), NumberStyles.None, CultureInfo.InvariantCulture, out brushIndex )
					&& brushIndex > 0 && brushIndex < bsp.Models.Length;
				if ( hasBrush )
					position += (bsp.Models[brushIndex].Mins + bsp.Models[brushIndex].Maxs) * 0.5f;
				if ( bsp.IsSkyboxPosition( position ) != skybox )
					continue;
				// Things that can move between regions (physics props) get their region tag from SourceRegionMap as they go.
				var region = skybox || IsMobile( className ) ? -1 : bsp.RegionAt( position );
				if ( !skybox && className == "trigger_once" && hasBrush )
					encounterTriggers.Add( (entity, brushIndex) );
				else if ( model is not null && model.StartsWith( '*' ) )
					BuildBrushEntity( bsp, entities, entity, className, model, region );
				else if ( model is not null && model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase )
					&& (className.StartsWith( "prop_", StringComparison.Ordinal ) || className.StartsWith( "item_", StringComparison.Ordinal )) )
					SpawnEntityProp( bsp, entities, entity, className, model, region );
				else if ( !skybox && Npcs.PlacedPrefab( className ) is { } npc )
				{
					if ( BuildNpc( entities, entity, className, npc, model ) is { StartHidden: true } hidden )
						hiddenNpcs.Add( hidden );
				}
				else if ( className == "info_player_start" && !skybox )
				{
					var spawn = new GameObject( true, className )
					{
						Parent = entities,
						LocalPosition = origin,
						LocalRotation = Rotation.FromYaw( entity.Angles.yaw )
					};
					spawn.AddComponent<SpawnPoint>();
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or FileNotFoundException or NotSupportedException )
			{
				Warn( $"entity '{entity.ClassName}' was not imported: {e.Message}" );
			}
		}

		BuildEncounterTriggers( bsp, entities, encounterTriggers, hiddenNpcs );
		BuildLights( bsp, root );
	}

	private NpcSpawn BuildNpc( GameObject parent, MapEntity entity, string className, string npc, string model )
	{
		if ( string.IsNullOrWhiteSpace( model ) || !model.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) )
			return null;
		var hidden = entity.Integer( "starthidden" ) != 0;
		var targetName = entity.Get( "targetname" );
		if ( hidden && string.IsNullOrWhiteSpace( targetName ) )
			return null;
		var modelPath = model.Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		var prefab = $"mount://{Host.Ident}/entities/npcs/{npc}.prefab";
		if ( Host.GetByPath( prefab ) is null || Host.GetByPath( $"mount://{Host.Ident}/{modelPath}.vmdl" ) is null )
			return null;
		// Armed humans come with the placement's gun; one carrying only a melee weapon is left out.
		string weapon = null;
		if ( npc == Combatants.Generic )
		{
			weapon = Combatants.PlacedWeapon( entity, className ) is { } item ? $"mount://{Host.Ident}/entities/weapons/{item}.prefab" : null;
			if ( weapon is null || Host.GetByPath( weapon ) is null )
				return null;
		}

		var placement = new GameObject( true, targetName ?? entity.ClassName )
		{
			Parent = parent,
			LocalPosition = entity.Vector( "origin" ),
			LocalRotation = Rotation.FromYaw( entity.Angles.yaw )
		};
		var spawn = placement.AddComponent<NpcSpawn>();
		spawn.Prefab = prefab;
		spawn.ModelPath = modelPath;
		spawn.Skin = entity.Integer( "skin" );
		spawn.Weapon = weapon;
		spawn.Neutral = npc == Combatants.Generic && !Combatants.IsHostile( entity );
		spawn.StartHidden = hidden;
		return spawn;
	}

	/// <summary>
	/// Entities that can leave the region they were placed in. They get no fixed region: they carry
	/// <see cref="SourceRegionMap.MobileTag"/> and the map tags them by where they are. Pickups and containers stay put.
	/// </summary>
	internal static bool IsMobile( string className ) => className.StartsWith( "prop_physics", StringComparison.OrdinalIgnoreCase )
		|| className.StartsWith( "npc_", StringComparison.OrdinalIgnoreCase ) || className.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase )
		|| className.Equals( "prop_ragdoll", StringComparison.OrdinalIgnoreCase );

	private void BuildBrushEntity( BspFile bsp, GameObject parent, MapEntity entity, string className, string model, int region )
	{
		if ( IsVolumeBrush( className ) )
			return;
		if ( !int.TryParse( model.AsSpan( 1 ), NumberStyles.None, CultureInfo.InvariantCulture, out var index ) || index <= 0 || index >= bsp.Models.Length )
			throw new InvalidDataException( $"brush model '{model}' does not exist" );
		if ( !_brushModels.TryGetValue( index, out var brush ) )
			_brushModels.Add( index, brush = BuildBrushModel( bsp, index ) );

		var visible = entity.Integer( "rendermode" ) != 10 && (entity.Integer( "effects" ) & 32) == 0
			&& !(className == "func_brush" && entity.Integer( "StartDisabled" ) != 0)
			&& !(className == "func_wall_toggle" && (entity.Integer( "spawnflags" ) & 1) != 0);
		var moving = !skybox && IsMover( className );
		var solid = className switch
		{
			"func_illusionary" => false,
			"func_brush" => entity.Integer( "Solidity" ) != 1,
			"func_lod" => entity.Integer( "Solid" ) == 0,
			_ => true
		};
		var instance = new GameObject( true, entity.Get( "targetname" ) ?? className )
		{
			Parent = parent,
			IsStatic = !moving,
			LocalPosition = entity.Vector( "origin" ),
			LocalRotation = IgnoresAngles( entity ) ? Rotation.Identity : Rotation.From( entity.Angles )
		};
		instance.Tags.Add( "world" );
		TagRegion( instance, region );
		if ( brush is not null )
		{
			var renderer = instance.AddComponent<ModelRenderer>( false );
			renderer.Model = brush;
			MarkSkybox( renderer );
			renderer.Enabled = visible;
		}

		if ( solid && !skybox && (visible || (className == "func_brush" && entity.Integer( "Solidity" ) == 2)) )
			BuildWorldPhysics( bsp, instance, index );
		if ( moving )
			AddMover( entity, className, instance, bsp.Models[index] );
		AddParentLink( entity, instance );
	}

	private void SpawnStaticProp( GameObject parent, MapProp prop, bool collide, bool shadows = true, int region = -1 )
	{
		var model = LoadPropModel( prop.Model );
		if ( model is null )
			return;
		var instance = new GameObject( true, prop.Name )
		{
			Parent = parent,
			IsStatic = true,
			LocalPosition = prop.Position,
			LocalRotation = Rotation.From( prop.Angles )
		};
		instance.Tags.Add( "world" );
		TagRegion( instance, region );
		var renderer = instance.AddComponent<ModelRenderer>();
		renderer.Model = model;
		MarkSkybox( renderer );
		renderer.MaterialGroup = GetSkin( model, prop.Skin );
		if ( !shadows )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		if ( prop.Lighting is { } lighting )
		{
			// A detail object takes no light from the scene: it draws with the light vrad baked into its record.
			// Drawing it unlit and tinted by that light (in buckets) is inferred from the lump, not recovered from the renderer.
			for ( var i = 0; i < model.Materials.Length; i++ )
				if ( UnlitDetailMaterial( model.Materials[i], lighting ) is { } unlit )
					renderer.Materials.SetOverride( i, unlit );
		}
		if ( collide && !skybox && model.Physics is not null )
		{
			var collider = instance.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
		else if ( collide && !skybox )
		{
			// A static prop with no .phy still collides as its model's box: sp_tutorial_1's CrateChair is SOLID_VPHYSICS with
			// no .phy, and the shooting lesson's bottles rest on it in retail. That fallback is inferred from that, not
			// recovered from the engine; it covers SOLID_BBOX and SOLID_OBB props too. The render bounds stand in for the
			// MDL's hull bounds, and an OBB prop's box turns with it as the object does.
			var box = instance.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			box.Static = true;
		}
	}


	/// <summary>
	/// Tells <c>vtmb_world</c> the renderer is part of the 3D skybox, whose unlit sky layers then draw behind anything
	/// already drawn, as Source's skybox pass did.
	/// </summary>
	private void MarkSkybox( ModelRenderer renderer )
	{
		if ( skybox )
			renderer.Attributes.Set( "VtmbSkybox", 1f );
	}

	private readonly Dictionary<(Material, int, int, int), Material> _unlitDetailMaterials = new();

	/// <summary>
	/// An unlit copy of a detail object's material lit by <paramref name="light"/>. The shared surface shader takes no
	/// per-instance tint, so lights are rounded to half stops per channel and objects in the same bucket share a material.
	/// </summary>
	private Material UnlitDetailMaterial( Material material, Vector3 light )
	{
		if ( material is null )
			return null;
		static int Stop( float value ) => value <= 1f / 4096 ? int.MinValue : (int)MathF.Round( MathF.Log2( value ) * 2 );
		static float Light( int stop ) => stop == int.MinValue ? 0 : MathF.Pow( 2, stop / 2f );
		var key = (material, Stop( light.x ), Stop( light.y ), Stop( light.z ));
		if ( !_unlitDetailMaterials.TryGetValue( key, out var unlit ) )
		{
			try
			{
				unlit = Host.CreateMaterialVariant( material, $"{System.IO.Path.ChangeExtension( material.Name, null )}_unlit{_unlitDetailMaterials.Count}.vmat" );
				unlit.Set( "g_vSourceColorTint", new Vector3( Light( key.Item2 ), Light( key.Item3 ), Light( key.Item4 ) ) );
			}
			catch ( InvalidOperationException e )
			{
				Log.Trace( $"detail material '{material.Name}' has no unlit variant: {e.Message}" );
			}
			_unlitDetailMaterials.Add( key, unlit );
		}
		return unlit;
	}

	/// <summary>
	/// Entity props keep their model, skin and collision. Physics props simulate unless spawned with motion
	/// disabled. Other props are static, with a use target on manholes that link to a teleport.
	/// </summary>
	private void SpawnEntityProp( BspFile bsp, GameObject parent, MapEntity entity, string className, string path, int region )
	{
		var model = LoadPropModel( path );
		if ( model is null )
			return;
		var physics = className.StartsWith( "prop_physics", StringComparison.Ordinal ) && !skybox;
		// StartHidden props begin with both rendering and collision inactive.
		var instance = new GameObject( entity.Integer( "StartHidden" ) == 0, entity.Get( "targetname" ) ?? className )
		{
			Parent = parent,
			IsStatic = !physics,
			LocalPosition = entity.Vector( "origin" ),
			LocalRotation = Rotation.From( entity.Angles )
		};
		TagRegion( instance, region );
		if ( IsMobile( className ) )
			TagMobile( instance );
		AddParentLink( entity, instance );
		// Nothing animates, so props draw in their bind pose through a plain renderer. Hidden props are created
		// disabled rather than enabled and then switched off.
		var renderer = instance.AddComponent<ModelRenderer>( false );
		renderer.Model = model;
		MarkSkybox( renderer );
		renderer.MaterialGroup = GetSkin( model, entity.Integer( "skin" ) );
		var color = entity.Vector( "rendercolor", new Vector3( 255, 255, 255 ) ) / 255;
		renderer.Tint = new Color( color.x, color.y, color.z, entity.Integer( "rendermode" ) != 0 ? entity.Number( "renderamt", 255 ) / 255 : 1 );
		if ( entity.Integer( "disableshadows" ) != 0 )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Enabled = entity.Integer( "rendermode" ) != 10 && (entity.Integer( "effects" ) & 32) == 0;

		if ( !skybox && className == "prop_switch" && entity.Get( "soundgroup" )?.Equals( "manhole_cover", StringComparison.OrdinalIgnoreCase ) == true )
			AddManholeTravel( bsp, entity, instance, model.Bounds );

		var solid = entity.Integer( "solid", 6 ) != 0 && className is not ("prop_ragdoll" or "prop_doorknob") && !className.StartsWith( "item_", StringComparison.Ordinal );
		if ( !solid || skybox || model.Physics is null )
			return;
		var collider = instance.AddComponent<ModelCollider>();
		collider.Model = model;
		if ( physics )
		{
			var body = instance.AddComponent<Rigidbody>();
			body.MotionEnabled = (entity.Integer( "spawnflags" ) & 8) == 0;
			body.StartAsleep = (entity.Integer( "spawnflags" ) & 1) != 0;
		}
		else
		{
			collider.Static = true;
		}
	}

	private Model LoadPropModel( string path )
	{
		path = path.Replace( '\\', '/' ).ToLowerInvariant();
		if ( _propModels.TryGetValue( path, out var model ) )
			return model;
		try
		{
			model = Host.LoadContentModel( path );
			if ( model is null || !model.IsValid || model.IsError )
				model = null;
		}
		catch ( FileNotFoundException )
		{
			model = null;
		}

		if ( model is null )
			Warn( $"prop model '{path}' is missing or could not be loaded; its instances were omitted" );
		_propModels.Add( path, model );
		return model;
	}

	private static string GetSkin( Model model, int index )
	{
		if ( index <= 0 )
			return null;
		var skin = $"Skin {index}";
		for ( var i = 0; i < model.MaterialGroupCount; i++ )
			if ( model.GetMaterialGroupName( i ) == skin )
				return skin;
		return null;
	}

	/// <summary>
	/// Real-time lights from the compiled WORLDLIGHTS lump. World surfaces already carry their baked light, so these
	/// light models and props as Bloodlines' model light cache did. They are spawned without the transmissive
	/// contribution, which is how the world shader tells them from lights it should add (a flashlight). Lights are
	/// unshadowed; switchable lights spawned off are left out. Unstyled lights outside the skybox light models through
	/// the leaf probes instead and are skipped here.
	/// </summary>
	private const Light.LightContribution MapLightContribution = Light.LightContribution.Diffuse | Light.LightContribution.Specular;

	private void BuildLights( BspFile bsp, GameObject root )
	{
		if ( bsp.WorldLights.Length == 0 )
			return;
		var patterns = BspGeometry.BuildLightstylePatterns( bsp );
		var lights = new GameObject( true, "lights" ) { Parent = root, IsStatic = true };
		var count = 0;
		var ambient = false;
		for ( var index = 0; index < bsp.WorldLights.Length; index++ )
		{
			var light = bsp.WorldLights[index];
			// The model light probes light models with this one (Map.ModelLightProbes.cs).
			if ( !skybox && _indexedLights.Contains( index ) )
				continue;
			var style = light.Style is >= 0 and < LightmapCodec.StyleCount ? LightmapCodec.StyleValue( patterns[light.Style], 0 ) : 1;
			// A styled point or spot light is spawned at a style value of 1 and scaled by SourceStyledLight, even when it
			// starts dark: it can flicker or be switched on.
			var styled = light.Style is > 0 and < LightmapCodec.StyleCount
				&& light.Type is BspWorldLightType.Point or BspWorldLightType.Spotlight;
			if ( styled )
				style = 1;
			else if ( style <= 0 )
				continue;
			switch ( light.Type )
			{
				case BspWorldLightType.Point or BspWorldLightType.Spotlight:
					{
						if ( bsp.IsSkyboxPosition( light.Origin ) != skybox )
							continue;
						var radiance = light.Intensity * (style / light.Falloff( 100 ));
						if ( Math.Max( radiance.x, Math.Max( radiance.y, radiance.z ) ) < 1.0f / 255 )
							continue;
						var instance = new GameObject( true, $"light_{count++}" )
						{
							Parent = lights,
							IsStatic = true,
							LocalPosition = light.Origin,
							LocalRotation = Rotation.LookAt( light.Normal.LengthSquared > 0 ? light.Normal : Vector3.Down )
						};
						TagRegion( instance, bsp.RegionAt( light.Origin ) );
						// Inside the scaled skybox, distances are in skybox units: widen the reach and keep the inverse-square
						// brightness at the same skybox-space distance.
						var radius = (light.Radius > 0 ? light.Radius : CutoffDistance( light, style )) * _skyboxScale;
						radiance *= _skyboxScale * _skyboxScale;
						if ( light.Type == BspWorldLightType.Spotlight )
						{
							var spot = instance.AddComponent<SpotLight>();
							spot.LightColor = new Color( radiance.x, radiance.y, radiance.z );
							spot.Radius = radius;
							spot.ConeOuter = Math.Min( MathF.Acos( Math.Clamp( light.StopDot2, 0, 1 ) ) * 180 / MathF.PI, 90 );
							spot.ConeInner = Math.Min( MathF.Acos( Math.Clamp( light.StopDot, 0, 1 ) ) * 180 / MathF.PI, spot.ConeOuter );
							spot.Shadows = false;
							spot.Contribution = MapLightContribution;
						}
						else
						{
							var point = instance.AddComponent<PointLight>();
							point.LightColor = new Color( radiance.x, radiance.y, radiance.z );
							point.Radius = radius;
							point.Shadows = false;
							point.Contribution = MapLightContribution;
						}
						if ( styled )
						{
							var follower = instance.AddComponent<SourceStyledLight>();
							follower.Style = light.Style;
							follower.Color = new Color( radiance.x, radiance.y, radiance.z );
						}
						break;
					}
				case BspWorldLightType.SkyLight when !skybox:
					{
						var sun = new GameObject( true, "light_environment" )
						{
							Parent = lights,
							LocalRotation = Rotation.LookAt( light.Normal.LengthSquared > 0 ? light.Normal : Vector3.Down )
						};
						var directional = sun.AddComponent<DirectionalLight>();
						directional.LightColor = new Color( light.Intensity.x * style, light.Intensity.y * style, light.Intensity.z * style );
						directional.Shadows = false;
						directional.Contribution = MapLightContribution;
						break;
					}
				case BspWorldLightType.SkyAmbient when !skybox && !ambient:
					{
						// Every light_environment shares one ambient; later duplicates carry the same colour.
						ambient = true;
						lights.AddComponent<AmbientLight>().Color = new Color( light.Intensity.x * style, light.Intensity.y * style, light.Intensity.z * style );
						break;
					}
			}
		}
	}

	/// <summary>Where a light's radiance falls below one stored luxel step, capped to keep culling useful.</summary>
	private static float CutoffDistance( BspWorldLight light, float style )
	{
		var brightest = Math.Max( light.Intensity.x, Math.Max( light.Intensity.y, light.Intensity.z ) ) * style * 255;
		float distance;
		if ( light.Quadratic > 0 )
			distance = MathF.Sqrt( brightest / light.Quadratic );
		else if ( light.Linear > 0 )
			distance = brightest / light.Linear;
		else
			distance = 2048;
		return Math.Clamp( distance, 32, 2048 );
	}
}
