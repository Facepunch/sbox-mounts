using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Adds the lights, weapons and water that are placed in cells.
/// </summary>
public sealed class SkyrimCellBuilder( SkyrimMount host, SkyrimPlugins plugins ) : CellBuilder( host, plugins )
{
	/// <summary>
	/// Skyrim's lights fade out with 1 - (distance / radius)², in gamma space. These scale the engine's inverse and
	/// inverse square falloffs for the closest fit to that in linear space.
	/// </summary>
	const float InverseFit = 0.474f, InverseSquareFit = 0.16f;

	/// <summary>The engine's quadratic attenuation is for this distance, squared.</summary>
	const float QuadraticScale = 100 * 100;

	const float MaxSpotAngle = 85;

	/// <summary>Keys in one loop of flickering, and how many of those there are to each of the light's cycles.</summary>
	const int FlickerKeys = 32, FlickerKeysPerCycle = 4;

	const int PulseKeys = 16;

	/// <summary>How far below its surface placed water can be swum in.</summary>
	const float WaterDepth = 128;

	public override Reference Resolve( Reference reference ) => reference with { Base = plugins.ResolveItem( reference ) };

	protected override bool AddSpecial( Reference reference, CellObjects include, out GameObject added )
	{
		added = null;
		if ( plugins.Lights.TryGetValue( reference.Base, out var light ) )
		{
			if ( (include & CellObjects.Fixtures) != 0 )
				added = AddLight( reference, light );
			return true;
		}

		// Those that aren't mounted are like any other item.
		var ammo = plugins.Ammo.GetValueOrDefault( reference.Base );
		var weapon = plugins.Weapons.GetValueOrDefault( reference.Base );
		var path = ammo is not null ? host.FindAmmo( ammo ) : weapon is not null ? host.FindWeapon( weapon ) : null;
		if ( path is null )
			return false;
		if ( (include & CellObjects.Shared) == 0 )
			return true;

		added = AddPickup( reference, ammo?.EditorId ?? weapon.EditorId, path );
		if ( added?.GetComponent<CreationAmmoPickup>() is { } pickup )
			pickup.Amount = reference.Plugin.ReadFields( reference.Record ).FirstOrDefault( x => x.Type == "XCNT" ) is { Type: not null } count ? Math.Max( count.Int32(), 1 ) : 1;
		return added is not null;
	}

	/// <summary>
	/// Add something that can be picked up.
	/// </summary>
	GameObject AddPickup( Reference reference, string name, string path )
	{
		if ( GameObject.GetPrefab( $"mount://{host.Ident}/{path}" ) is not { } prefab || !prefab.IsValid() )
			return null;

		var go = prefab.Clone( new CloneConfig { Transform = Transform.Zero.WithScale( reference.Scale ), StartEnabled = true, Name = name } );
		Place( go, reference.Placement );
		// Many hang on walls, or lean against something.
		if ( go.GetComponent<Rigidbody>() is { } body )
			body.StartAsleep = true;
		return go;
	}

	protected override (SoundEvent Open, SoundEvent Close) FindSounds( Reference reference, NifDoor door )
	{
		var (open, close) = plugins.FindSounds( reference.Base, door );
		return (LoadSound( open ), LoadSound( close ));

		SoundEvent LoadSound( SoundForm sound ) =>
			sound?.Files.Any( host.HasFile ) == true ? GameResource.Load<SoundEvent>( $"mount://{host.Ident}/{SkyrimWeapons.SoundPath( sound )}" ) : null;
	}

	/// <summary>
	/// Placed water looks like its form, and can be swum in.
	/// </summary>
	protected override void FinishFixture( Reference reference, GameObject go, Model model )
	{
		if ( !plugins.PlacedWaters.TryGetValue( reference.Base, out var form ) )
			return;

		if ( go.GetComponent<ModelRenderer>() is not null )
		{
			var water = go.AddComponent<CreationWater>( false );
			(water.Mount, water.Form, water.Groups) = (host.Ident, form, host.FindModelLoader( host.ModelPathOf( reference.Base ) )?.WaterGroups ?? 0);
			water.Enabled = true;
		}

		// Water has no thickness of its own.
		var bounds = model.Bounds;
		var volume = new GameObject( go, true, "Water" );
		volume.Tags.Add( "water" );
		var box = volume.AddComponent<BoxCollider>();
		box.IsTrigger = true;
		box.Surface = Surface.FindByName( "water" );
		box.Scale = bounds.Size.WithZ( bounds.Size.z + WaterDepth );
		box.Center = bounds.Center.WithZ( bounds.Maxs.z - box.Scale.z / 2 );
	}

	GameObject AddLight( Reference reference, LightForm form )
	{
		var adjustment = SkyrimPlugins.ReadLightAdjustment( reference );
		float fade = form.Fade + adjustment.Fade;
		float radius = (form.Radius + adjustment.Radius) * host.Units.Scale;
		if ( fade <= 0 || radius <= 0 )
			return null;

		var go = new GameObject( true, form.EditorId );
		Place( go, reference.Placement );

		Light light;
		if ( form.IsSpot )
		{
			// They shine along the game's +X.
			go.WorldRotation *= Rotation.LookAt( Vector3.Right, Vector3.Up );
			var spot = go.AddComponent<SpotLight>();
			spot.Radius = radius;
			spot.Attenuation = QuadraticScale / (InverseSquareFit * radius * radius);
			spot.ConeInner = 0;
			spot.ConeOuter = Math.Clamp( (form.FieldOfView + adjustment.FieldOfView) / 2, 1, MaxSpotAngle );
			light = spot;
		}
		else
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = radius;
			point.Attenuation = 0;
			point.LinearAttenuation = 1 / (InverseFit * radius);
			light = point;
		}

		light.LightColor = SkyrimLight.ToLinear( form.Color, fade );
		light.Shadows = form.HasShadows;
		Animate( light, form, fade, reference.FormId );
		return go;
	}

	static void Animate( Light light, LightForm form, float fade, uint seed )
	{
		if ( !form.Flickers && !form.Pulses || form.Amplitude <= 0 || form.Frequency <= 0 )
			return;

		// Everyone should see a light do the same thing.
		var random = new Random( (int)seed );
		int count = form.Flickers ? FlickerKeys : PulseKeys;
		var keys = new Curve.Frame[count + 1];
		for ( int i = 0; i < count; i++ )
		{
			float time = (float)i / count;
			float drop = form.Flickers ? random.NextSingle() : (1 - MathF.Cos( time * MathF.Tau )) / 2;
			keys[i] = new Curve.Frame( time, MathF.Pow( Math.Max( 1 - drop * form.Amplitude / fade, 0 ), SkyrimLight.Gamma ) );
		}
		keys[count] = new Curve.Frame( 1, keys[0].Value );

		light.AnimationPattern = LightAnimationPattern.Custom;
		light.AnimationCurve = new Curve( keys );
		light.AnimationDuration = (form.Flickers ? (float)FlickerKeys / FlickerKeysPerCycle : 1) / form.Frequency;
		light.AnimationTimeOffset = random.NextSingle() * light.AnimationDuration;
		light.AnimationEnabled = true;
	}
}
