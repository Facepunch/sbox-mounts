using System;
using System.Runtime.CompilerServices;

namespace GoldSrc.HalfLife;

internal readonly record struct GibPresentation( string ModelPath, int Head, IReadOnlyList<int> Limbs = null );

[Hide]
public sealed class Gib : Component, Component.ICollisionListener
{
	Npc.BloodColor _blood;
	int _decals = 5;
	TimeSince _age;
	float _checkLandingAfter = 4, _lifeAfterLanding = 25;
	TimeUntil _fade;
	bool _landed;
	bool _fading;
	float _fadeStartAlpha;
	bool _fleshShard;
	GameMount _bloodMount;
	internal long ScatterKey { get; private set; }
	static readonly ConditionalWeakTable<Material, Material> FadeMaterials = new();

	internal static void Scatter( BBox hull, Vector3 eye, Vector3 direction, float health, bool human, Npc.BloodColor blood,
		int pieces = 4, bool skull = true, string sourceModel = null, int headVariant = -1 )
	{
		Vector3? headTarget = null;
		if ( human && skull && Game.Random.Int( 0, 100 ) <= 5 )
			headTarget = Game.ActiveScene.GetAllComponents<PlayerController>().MinBy( p => p.WorldPosition.DistanceSquared( eye ) )?.EyeTransform.Position;
		ScatterPieces( hull, eye, direction, health, human, blood, pieces, skull, headTarget, Game.Random.Next(), sourceModel, headVariant );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ScatterPieces( BBox hull, Vector3 eye, Vector3 direction, float health, bool human, Npc.BloodColor blood,
		int pieces, bool skull, Vector3? headTarget, int seed, string sourceModel, int headVariant )
	{
		var sourceMount = GetModelMount( sourceModel );
		var presentation = sourceMount?.GetGibPresentation( sourceModel );
		var model = presentation is { } configured ? Model.Load( configured.ModelPath ) : null;
		if ( !model.IsValid() || model.IsError )
		{
			presentation = null;
			if ( Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ) return;
			var file = human ? "hgibs" : "agibs";
			var path = mount.GameDirs.OrderByDescending( dir => sourceModel?.StartsWith( $"mount://hl1/{dir}/" ) == true )
				.Select( dir => $"mount://hl1/{dir}/models/{file}.mdl.vmdl" ).FirstOrDefault( name => mount.GetByPath( name ) is ModelLoader );
			if ( path is null ) return;
			model = Model.Load( path );
		}
		if ( !model.IsValid() || model.IsError || model.Parts.All.FirstOrDefault() is not { } part ) return;
		var bloodMount = presentation.HasValue ? sourceMount : null;
		var scale = health > -50 ? 0.7f : health > -200 ? 2 : 4;
		// The human model also contains prop pieces. Monsters only use its first six choices.
		var lastPiece = System.Math.Min( human ? 6 : 4, part.Choices.Count ) - 1;
		if ( lastPiece < (human ? 1 : 0) ) return;
		var random = new System.Random( seed );
		if ( skull && (human || presentation.HasValue) )
		{
			var velocity = headTarget is { } target ? (target - eye).Normal * 300 + Vector3.Up * 100
				: new Vector3( random.Float( -100, 100 ), random.Float( -100, 100 ), random.Float( 200, 300 ) );
			var head = presentation.HasValue && headVariant >= 0 ? headVariant : presentation?.Head ?? 0;
			if ( (uint)head < part.Choices.Count )
				SpawnTracked( model, part.Name, head, eye, velocity * scale, blood, ScatterKeyFor( seed, 1 ),
					random: random, bloodMount: bloodMount );
		}
		for ( int i = 0; i < pieces; ++i )
		{
			var velocity = (direction + random.VectorInCube( 0.25f )) * random.Float( 300, 400 ) * scale;
			var variant = presentation?.Limbs is { } limbs && i < limbs.Count
				? limbs[i]
				: random.Int( human ? 1 : 0, lastPiece );
			SpawnTracked( model, part.Name, variant, random.VectorInCube( hull ) + Vector3.Up, velocity, blood, ScatterKeyFor( seed, i + 2 ),
				random: random, bloodMount: bloodMount );
		}
	}

	// Each scatter runs locally on every peer. Use its shared seed and piece index to identify the same gib.
	internal static long ScatterKeyFor( int seed, int index ) => ((long)seed << 32) | (uint)index;

	internal void Consume()
	{
		// Destruction is deferred. Clear the key now so another swing cannot claim this piece.
		ScatterKey = 0;
		GameObject.Destroy();
	}

	static GameMount GetModelMount( string path )
	{
		const string scheme = "mount://";
		var mountEnd = path?.StartsWith( scheme, StringComparison.Ordinal ) == true ? path.IndexOf( '/', scheme.Length ) : -1;
		return mountEnd < 0 ? null : Sandbox.Mounting.Directory.Get( path[scheme.Length..mountEnd] ) as GameMount;
	}

	internal static void Spawn( Model model, string group, int variant, Vector3 point, Vector3 velocity, Npc.BloodColor blood, float fadeAfter = 0,
		System.Random random = null, bool fleshShard = false, GameMount bloodMount = null )
		=> SpawnTracked( model, group, variant, point, velocity, blood, 0, fadeAfter, random, fleshShard, bloodMount );

	internal static void SpawnTracked( Model model, string group, int variant, Vector3 point, Vector3 velocity, Npc.BloodColor blood, long scatterKey,
		float fadeAfter = 0, System.Random random = null, bool fleshShard = false, GameMount bloodMount = null )
	{
		if ( GetModelMount( model.ResourcePath )?.GetByPath( model.ResourcePath ) is not ModelLoader loader ) return;
		if ( loader.GibHull( group, variant ) is not { Count: >= 4 } points ) return;

		var gib = Create( point, blood );
		var go = gib.GameObject;
		gib.ScatterKey = scatterKey;
		gib._bloodMount = bloodMount;
		gib._fleshShard = fleshShard;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.SetBodyGroup( group, variant );
		var collider = go.AddComponent<HullCollider>();
		collider.Type = HullCollider.PrimitiveType.Points;
		collider.Points = points;
		gib.Launch( collider, velocity, fadeAfter, random );
	}

	internal static Gib Create( Vector3 point, Npc.BloodColor blood )
	{
		var go = new GameObject( false, "Gib" ) { NetworkMode = NetworkMode.Never, WorldPosition = point };
		go.Flags |= GameObjectFlags.NotSaved;
		go.Tags.Add( "debris" );
		go.Tags.Add( "nocollide_props" );
		var gib = go.AddComponent<Gib>();
		gib._blood = blood;
		return gib;
	}

	internal string ImpactSound { get; set; }
	internal void Launch( Collider collider, Vector3 velocity, float fadeAfter, System.Random random = null, bool emitted = false )
	{
		var go = GameObject;
		collider.Friction = 0.55f;
		collider.ColliderFlags |= ColliderFlags.IgnoreTraces;
		collider.Elasticity = 0.5f;
		var body = go.AddComponent<Rigidbody>();
		body.RigidbodyFlags |= RigidbodyFlags.DisableCollisionSounds;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		if ( _fleshShard ) body.GravityScale = 0.5f;
		go.Enabled = true;
		body.Velocity = _fleshShard ? velocity : velocity.ClampLength( 1500 );
		random ??= Game.Random;
		if ( _fleshShard )
		{
			if ( random.Int( 0, 255 ) < 200 ) body.AngularVelocity = random.VectorInCube( 256 ) * (MathF.PI / 180);
		}
		else if ( fadeAfter == 0 || emitted )
			body.AngularVelocity = new Vector3( 0, random.Float( 100, 200 ).DegreeToRadian(), random.Float( 100, 300 ).DegreeToRadian() );
		_age = 0;
		if ( emitted )
		{
			_checkLandingAfter = MathF.Min( 4, fadeAfter );
			_lifeAfterLanding = fadeAfter < 4 ? 0 : fadeAfter;
		}
		else if ( fadeAfter > 0 )
		{
			_landed = true;
			_fade = fadeAfter;
		}
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( collision.Other.IsTrigger || collision.Other.Body?.BodyType != PhysicsBodyType.Static ) return;
		if ( (_fleshShard || ImpactSound is not null) && Game.Random.Int( 0, _fleshShard ? 5 : 2 ) == 0 && Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
		{
			var volume = 0.8f * MathF.Min( 1, MathF.Abs( collision.Contact.Speed.z ) / 450 );
			var pitch = Game.Random.Int( 0, 3 ) == 0 ? Game.Random.Float( 0.95f, 1.05f ) : 1;
			if ( volume > 0 ) NpcAudio.Play( mount.NpcAudio.Find( ImpactSound ?? "debris/flesh" ), collision.Contact.Point, volume, pitch );
		}
		if ( _decals <= 0 || _blood == Npc.BloodColor.None ) return;
		// BounceGibTouch stains the surface beneath the gib, including on a sloped floor.
		var start = WorldPosition + Vector3.Up * 8;
		var floor = Scene.Trace.Ray( start, start + Vector3.Down * 24 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player", "playercontroller", "ragdoll", "debris" ).Run();
		if ( !floor.Hit || floor.StartedSolid ) return;
		BloodEffects.PlaceDecal( _blood, floor.EndPosition, floor.Normal, Game.Random.Int( 1, 6 ), _bloodMount );
		_decals--;
	}

	protected override void OnUpdate()
	{
		if ( !_landed )
		{
			if ( WorldPosition.z < -32768 ) { GameObject.Destroy(); return; }
			if ( _age < _checkLandingAfter || GetComponent<Rigidbody>() is { Sleeping: false } ) return;
			_landed = true;
			_fade = _lifeAfterLanding;
			if ( Networking.IsHost && _blood != Npc.BloodColor.None )
				Scene.GetSystem<Sandbox.Npcs.NpcSystem>().EmitStimulus( "meat", WorldPosition, GameObject, 384, 25 );
		}
		if ( _fade > 0 ) return;
		if ( GetComponent<SpriteRenderer>() is { } sprite )
		{
			var opacity = sprite.Color.a - Time.Delta * (70f / 255f);
			if ( opacity <= 0 ) GameObject.Destroy();
			else sprite.Color = sprite.Color.WithAlpha( opacity );
			return;
		}
		if ( GetComponent<ModelRenderer>() is not {} renderer ) { GameObject.Destroy(); return; }
		if ( !_fading )
		{
			_fading = true;
			_fadeStartAlpha = renderer.Tint.a;
			SetFadeEnabled( renderer, true );
		}
		var alpha = _fadeStartAlpha + (float)_fade * (_fleshShard ? 0.5f : 70f / 255f);
		if ( alpha <= 0 ) GameObject.Destroy();
		else renderer.Tint = renderer.Tint.WithAlpha( alpha );
	}

	internal static void SetFadeEnabled( ModelRenderer renderer, bool enabled )
	{
		for ( int i = 0; i < renderer.Materials.Count; i++ )
		{
			var material = renderer.Materials.GetOriginal( i );
			if ( !material.IsValid() ) continue;
			if ( enabled ) renderer.Materials.SetOverride( i, FadeMaterials.GetValue( material, CreateFadeMaterial ) );
			else if ( FadeMaterials.TryGetValue( material, out var fade ) && renderer.Materials.GetOverride( i ) == fade )
				renderer.Materials.SetOverride( i, null );
		}
	}

	static Material CreateFadeMaterial( Material original )
	{
		var copy = original.CreateCopy();
		copy.SetFeature( "F_STUDIO_FADE", 1 );
		return copy;
	}
}
