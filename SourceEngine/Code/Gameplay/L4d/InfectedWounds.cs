using System;
using System.Globalization;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// A common infected's wounds, as the second game cuts them: each is an entry of the game's scripts/damagecutout*.txt,
/// at most two at once (the client's m_iRequestedWound1/2). A wound:
/// <list type="bullet">
/// <item>swaps the body to its _wounded skin, whose Infected materials ($wounded) cull the pixels inside the entry's
/// Primary ellipsoid, given in the model's own vertex space, with the ragged edge and blood of $woundcutouttexture,
/// and everything inside its Secondary one (a severed limb or half);</item>
/// <item>bone-merges the entry's Model, the meat inside the hole;</item>
/// <item>throws all of its Gibs with client.dll's spread (z_gib_spread_force, _torque, _randomize), gone after
/// z_gib_despawn_time (10 s);</item>
/// <item>plays one of its weighted ParticleEffects at its ParticleAttach attachment (z_wound_particles 1).</item>
/// </list>
/// Entries are picked following server.dll's infected damage handler (disassembled): a bullet from magnum, rifle, sniper,
/// shotgun, M60 or minigun ammo takes a "gunshot" entry whose HitBoxes hold the hitbox hit (Fatal ones on a killing
/// blow; sniper and hunting rifle head hits count as hitbox 14), an M60 or minigun round any "explosion" one; a blast or chainsaw takes any "explosion" or "chainsaw" entry; a melee weapon that decapitates takes a
/// "decapitate" entry on its hitbox, a DMG_SLASH one a "dismember" or "slash" entry on its hitbox (a slash entry needing
/// the swing's startdir and enddir and Back when the attacker faces the infected's way), a DMG_CLUB one only "blunt"
/// entries (the scripts have none). Of up to eight candidates one is taken at random, then requested as RequestWound
/// does. As the game, a blast within a quarter of its full damage, a chainsaw and an M60/minigun round kill outright.
/// Guns of other games, which the game has none of, wound like rifles. Cvar defaults are read from the game's
/// client.dll and server.dll. The script per model (_female, _ceda, _laughriot, and _l4d1 for the first game's
/// models) is inferred.
/// </summary>
[Title( "L4D Infected Wounds" )]
[Category( "Left 4 Dead" )]
public sealed class InfectedWounds : Component, Component.IDamageable.IEvents
{
	// client.dll's gib throw: z_gib_spread_force, _torque and _randomize
	const float GibSpreadForce = 10000, GibSpreadTorque = 150, GibSpreadRandomize = 0.1f;
	const int MaxWounds = 2;

	/// <summary>The cutout script's entry index plus one, zero for none.</summary>
	[Sync( SyncFlags.FromHost )] int Wound1 { get; set; }
	[Sync( SyncFlags.FromHost )] int Wound2 { get; set; }

	/// <summary>The cutting hit's force, which the game's gibs carry on top of their spread.</summary>
	[Sync( SyncFlags.FromHost )] Vector3 HitForce { get; set; }

	/// <summary>A corpse's copy: shows the wounds it was given, takes no damage of its own.</summary>
	[Property, Sync( SyncFlags.FromHost )] public SkinnedModelRenderer Target { get; set; }

	(int, int) _shown;
	string _skinBeforeWounds;
	readonly List<GameObject> _woundModels = [];

	SkinnedModelRenderer Body => Target.IsValid() ? Target : GetComponent<BaseNpc>()?.Renderer as SkinnedModelRenderer;

	/// <summary>Host: cuts a wound now, by its entry's 1-based number in the model's script; a debug aid.</summary>
	public void Force( int entry )
	{
		Request( entry );
	}

	// server.dll makes a blast within a quarter of its full damage, a chainsaw (DMG_DISSOLVE) and an M60 or minigun
	// round (DMG_PLASMA) deal a common its whole health
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || Target.IsValid() || e.Victim != GameObject || e.Cancelled || !ForcesKill( e.DamageInfo ) ) return;
		if ( Npcs.HealthOf( GameObject ) is { } health ) e.AcceptedDamage = MathF.Max( e.AcceptedDamage, health.Health );
	}

	static string AmmoOf( DamageInfo info ) => info.Weapon?.GetComponent<Source1.Weapon>()?.Setup.Data?.PrimaryAmmo?.ToUpperInvariant();

	static bool IsChainsaw( DamageInfo info ) => info.Tags.Contains( "chainsaw" ) || info.Weapon?.GetComponent<L4d2.Chainsaw>() is not null;

	/// <summary>A blast within a quarter of its full damage (its projectile's or NpcBlast's).</summary>
	static bool NearBlast( DamageInfo info )
	{
		if ( !info.Tags.Contains( DamageTags.Explosion ) ) return false;
		var full = Hl2.NpcBlast.FullDamage.TryGetValue( info, out var blast ) ? (float)blast
			: info.Weapon?.GetComponent<Projectile>()?.Damage ?? 0;
		// shortcut: a blast of unknown full damage (other games' Explosion prefabs) counts as near; L4D's pipe bombs,
		// launcher grenades and exploding props all report it
		return full <= 0 || info.Damage * 4 > full;
	}

	static bool ForcesKill( DamageInfo info ) => NearBlast( info ) || IsChainsaw( info ) ||
		((info.Tags.Contains( DamageTags.Bullet ) || info.Tags.Contains( "buckshot" )) && AmmoOf( info ) is "AMMO_TYPE_M60" or "AMMO_TYPE_MINIGUN");

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || Target.IsValid() || e.Victim != GameObject || e.Cancelled || Wound2 != 0 ) return;
		var fatal = Npcs.HealthOf( GameObject ) is not { Health: > 0 };
		foreach ( var entry in Pick( e.DamageInfo, fatal ).ToArray() )
			if ( Request( entry ) ) HitForce = e.DamageInfo.Impulse ?? Vector3.Zero;
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( !Networking.IsHost || e.Victim != GameObject || Target.IsValid() || !e.Ragdoll.IsValid() ) return;
		// The corpse's body (it may be this body itself, handed over), not one of the wound models on it
		var model = Body?.Model;
		if ( e.Ragdoll.GetComponentsInChildren<SkinnedModelRenderer>().FirstOrDefault( r => r.Model == model && !_woundModels.Contains( r.GameObject ) ) is not { } corpse ) return;
		var copy = e.Ragdoll.AddComponent<InfectedWounds>();
		copy.Target = corpse;
		copy.CorpseModel = ModelPath;
		copy.CorpseMount = MountName;
		copy._skinBeforeWounds = _skinBeforeWounds;
		copy.Wound1 = Wound1;
		copy.Wound2 = Wound2;
		copy.HitForce = HitForce;
		// The corpse shows the holes now; a wound the killing blow cut, not yet shown here, still throws its gib from it
		copy._shown = _shown;
		(copy.CorpseShown1, copy.CorpseShown2) = _shown;
		foreach ( var meat in _woundModels ) if ( meat.IsValid() ) meat.Destroy();
		_woundModels.Clear();
		copy.Apply( effects: false );
		if ( e.Ragdoll.Network.Active ) e.Ragdoll.Network.Refresh( copy );
	}

	// A corpse's copy reaches clients by the ragdoll's refresh: it shows what the host's did, then throws what's fresh
	[Sync( SyncFlags.FromHost )] string CorpseModel { get; set; }
	[Sync( SyncFlags.FromHost )] string CorpseMount { get; set; }
	[Sync( SyncFlags.FromHost )] int CorpseShown1 { get; set; }
	[Sync( SyncFlags.FromHost )] int CorpseShown2 { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost || !Target.IsValid() ) return;
		_shown = (CorpseShown1, CorpseShown2);
		// The live body's meat may still hang on the body the corpse took over, as on the host before OnDied cleared it
		if ( Table() is { } table )
			foreach ( var child in Target.GameObject.Children.ToArray() )
				if ( table.Any( c => c.Model == child.Name ) ) child.Destroy();
		Apply( effects: false );
	}

	protected override void OnUpdate()
	{
		if ( _shown == (Wound1, Wound2) ) return;
		var fresh = (_shown.Item1 != Wound1 ? Wound1 : 0, _shown.Item2 != Wound2 ? Wound2 : 0);
		_shown = (Wound1, Wound2);
		Apply( effects: true, fresh.Item1, fresh.Item2 );
	}

	protected override void OnDestroy()
	{
		foreach ( var model in _woundModels ) if ( model.IsValid() ) model.Destroy();
	}

	string _mount;
	// Not kept while alive: InfectedModel may still swap the spawn's model
	string ModelPath => CorpseModel ?? Body?.Model?.ResourcePath;
	string MountName => _mount ??= CorpseMount ?? Body?.GetComponent<MountedModel>( true )?.MountName;

	IReadOnlyList<Cutout> Table() => MountName is { } mount && ModelPath is { } model ? Cutouts.For( mount, ScriptFor( model ) ) : null;

	/// <summary>The cutout script the model's wounds come from.</summary>
	static string ScriptFor( string model )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( model.Replace( ".vmdl", "" ) ).ToLowerInvariant();
		var classic = Prefabs.Npcs.Classic.Contains( name );
		var female = name.Contains( "female" );
		if ( name.Contains( "ceda" ) ) return "scripts/damagecutout_ceda.txt";
		if ( name.Contains( "riot" ) ) return "scripts/damagecutout_laughriot.txt";
		return (female, classic) switch
		{
			(true, true) => "scripts/damagecutout_female_l4d1.txt",
			(true, false) => "scripts/damagecutout_female.txt",
			(false, true) => "scripts/damagecutout_l4d1.txt",
			_ => "scripts/damagecutout.txt"
		};
	}

	// The ammo whose damage carries DMG_DISMEMBER (1 << 31 in server.dll's ammo table): pistol and SMG rounds
	// only wound a head in realism mode (z_head_damage_causes_wounds 0)
	static readonly HashSet<string> WoundingAmmo = ["AMMO_TYPE_PISTOL_MAGNUM", "AMMO_TYPE_ASSAULTRIFLE", "AMMO_TYPE_HUNTINGRIFLE",
		"AMMO_TYPE_SNIPERRIFLE", "AMMO_TYPE_SHOTGUN", "AMMO_TYPE_AUTOSHOTGUN", "AMMO_TYPE_BUCKSHOT", "AMMO_TYPE_M60", "AMMO_TYPE_MINIGUN"];

	const int MaxBlastCutoutsPerFrame = 16; // z_fatal_blast_max_ragdolls
	static float _blastFrame;
	static int _blastCount;

	/// <summary>
	/// Host: the entries this hit requests, 1-based, in order, as server.dll's infected damage handler picks them.
	/// </summary>
	IEnumerable<int> Pick( DamageInfo info, bool fatal )
	{
		if ( info is null || Table() is not { Count: > 0 } table ) yield break;
		var tags = info.Tags;
		var ammo = AmmoOf( info );
		var melee = info.Weapon?.GetComponent<L4d2.Melee>();
		var existing = Wound1 > 0 && Wound1 <= table.Count ? table[Wound1 - 1] : null;
		IEnumerable<int> Entries( Func<Cutout, bool> match ) => Enumerable.Range( 0, table.Count ).Where( i => match( table[i] ) );
		// Up to eight candidates, one at random
		int? Choose( IEnumerable<int> candidates ) => candidates.Take( 8 ).ToArray() is { Length: > 0 } list ? list[Game.Random.Next( list.Length )] + 1 : null;

		var bullet = tags.Contains( DamageTags.Bullet ) || tags.Contains( "buckshot" );
		// A blast farther out cuts nothing
		if ( tags.Contains( DamageTags.Explosion ) )
		{
			if ( !NearBlast( info ) ) yield break;
			// A blast cuts any explosion entry, regardless of hitbox; past the frame's cap the game atomizes the body
			if ( _blastFrame != Time.Now ) (_blastFrame, _blastCount) = (Time.Now, 0);
			if ( _blastCount++ > MaxBlastCutoutsPerFrame ) yield break;
			if ( Choose( Entries( c => c.Types.Contains( "explosion" ) ).OrderBy( _ => Game.Random.Next() ) ) is { } blast ) yield return blast;
			yield break;
		}
		if ( IsChainsaw( info ) )
		{
			if ( Choose( Entries( c => c.Types.Contains( "chainsaw" ) ).OrderBy( _ => Game.Random.Next() ) ) is { } saw ) yield return saw;
			yield break;
		}

		var hitbox = HitboxIndex( info );
		if ( melee is not null || tags.Contains( DamageTags.Melee ) )
		{
			if ( melee?.Decapitates == true && Choose( Entries( c => c.Types.Contains( "decapitate" ) && c.HitBoxes.Contains( hitbox ) ) ) is { } head )
			{
				yield return head;
				yield break;
			}
			var flags = melee?.DamageFlags ?? (tags.Contains( "slash" ) ? 4 : 128);
			// Behind: the attacker's yaw (a player's is its view's: here the swing's trace) within 90 degrees of the infected's
			var aim = info.Position - info.Origin;
			var yaw = aim.WithZ( 0 ).Length > 0.01f ? Rotation.LookAt( aim.WithZ( 0 ) ).Yaw() : info.Attacker?.WorldRotation.Yaw() ?? 0;
			var behind = info.Attacker.IsValid() && MathF.Abs( Angles.NormalizeAngle( yaw - WorldRotation.Yaw() ) ) < 90;
			var swing = melee?.CurrentSwing;
			var existingSlash = existing?.Types.Contains( "slash" ) == true;
			if ( Choose( Entries( c =>
			{
				if ( (flags & 4) != 0 && !c.Types.Contains( "dismember" ) && !c.Types.Contains( "slash" ) ) return false;
				if ( (flags & 128) != 0 && !c.Types.Contains( "blunt" ) ) return false;
				if ( c.Types.Contains( "slash" ) && (swing is null || existingSlash || c.Back != behind ||
					!string.Equals( c.SwingStart, swing.StartDirection, StringComparison.OrdinalIgnoreCase ) ||
					!string.Equals( c.SwingEnd, swing.EndDirection, StringComparison.OrdinalIgnoreCase )) ) return false;
				return c.HitBoxes.Contains( hitbox );
			} ) ) is { } cut ) yield return cut;
			yield break;
		}

		if ( !bullet ) yield break;
		// M60 and minigun rounds (damage bit 0x1000000) take an explosion entry instead
		if ( ammo is "AMMO_TYPE_M60" or "AMMO_TYPE_MINIGUN" )
		{
			if ( Choose( Entries( c => c.Types.Contains( "explosion" ) ).OrderBy( _ => Game.Random.Next() ) ) is { } torn ) yield return torn;
			yield break;
		}
		// shortcut: other games' guns have no L4D ammo type; they wound like the game's rifles, a guess
		if ( ammo is not null && ammo.StartsWith( "AMMO_TYPE_" ) && !WoundingAmmo.Contains( ammo ) ) yield break;
		// Sniper and hunting rifle head hits take the neck: hitboxes 15 and 16 become 14
		if ( ammo is "AMMO_TYPE_HUNTINGRIFLE" or "AMMO_TYPE_SNIPERRIFLE" && hitbox is 15 or 16 ) hitbox = 14;
		// A headshot (damage bit 0x40000000, likely DMG_HEADSHOT) may cut Fatal entries too; a shot stopped by the
		// collider carries no head tag, so the resolved box's bone decides as well
		var lethal = fatal || tags.Contains( DamageTags.Headshot ) ||
			(hitbox >= 0 && Body.Model.HitboxSet.All[hitbox].Bone?.Name?.Contains( "Head", StringComparison.OrdinalIgnoreCase ) == true);
		if ( Choose( Entries( c => c.Types.Contains( "gunshot" ) && (!c.Fatal || lethal) && c.HitBoxes.Contains( hitbox ) ) ) is { } shot )
			yield return shot;
	}

	/// <summary>
	/// Host: server.dll's RequestWound. A second wound needs neither to have a Secondary ellipsoid and the first's
	/// ExclusionList not to name it; an entry without HitBoxes replaces both.
	/// </summary>
	bool Request( int entry )
	{
		if ( Table() is not { } table || entry < 1 || entry > table.Count || entry == Wound1 || entry == Wound2 || Wound2 != 0 ) return false;
		var cutout = table[entry - 1];
		if ( cutout.HitBoxes.Length == 0 )
		{
			(Wound1, Wound2) = (entry, 0);
			return true;
		}
		if ( Wound1 == 0 )
		{
			Wound1 = entry;
			return true;
		}
		var existing = table[Wound1 - 1];
		// The game resolves each excluded model to the first entry that uses it
		if ( existing.Secondary is not null || cutout.Secondary is not null ||
			existing.Exclusions.Any( model => Enumerable.Range( 0, table.Count ).FirstOrDefault( i => table[i].Model == model, -1 ) == entry - 1 ) ) return false;
		Wound2 = entry;
		return true;
	}

	/// <summary>
	/// The hit's index in the model's default hitbox set, which the scripts' HitBoxes name. A hit on a hitbox only knows its
	/// bone, which has several boxes: it is the one nearest the hit. A shot stopped by the creature's own collider has no
	/// hitbox: it is the first box along the shot, as the game traces bullets against hitboxes.
	/// </summary>
	int HitboxIndex( DamageInfo info )
	{
		var body = Body;
		if ( body?.Model?.HitboxSet?.All is not { } all ) return -2;
		var bone = info.Hitbox?.Bone;
		var direction = (info.Position - info.Origin).Normal;
		var best = -2;
		var nearest = float.MaxValue;
		for ( var i = 0; i < all.Count; i++ )
		{
			if ( all[i].Shape is not BBox box || (bone is not null && all[i].Bone != bone) ) continue;
			if ( !body.TryGetBoneTransform( all[i].Bone, out var transform ) ) continue;
			float distance;
			if ( bone is not null )
				distance = box.ClosestPoint( transform.PointToLocal( info.Position ) ).Distance( transform.PointToLocal( info.Position ) );
			else
			{
				var ray = new Ray( transform.PointToLocal( info.Origin ), transform.NormalToLocal( direction ) );
				if ( direction.IsNearZeroLength || !box.Trace( ray, 100000, out distance ) ) continue;
			}
			if ( distance < nearest ) (nearest, best) = (distance, i);
		}
		return best;
	}

	void Apply( bool effects, int fresh1 = 0, int fresh2 = 0 )
	{
		var body = Body;
		if ( !body.IsValid() || Table() is not { } table ) return;
		Cutout Get( int entry ) => entry > 0 && entry <= table.Count ? table[entry - 1] : null;
		var wounds = new[] { Get( Wound1 ), Get( Wound2 ) };

		if ( wounds[0] is not null ) Wound( body );
		var attributes = body.Attributes;
		var used = Vector4.Zero;
		var slash = Vector2.Zero;
		for ( var w = 0; w < MaxWounds; w++ )
		{
			var cutout = wounds[w];
			if ( cutout is null ) continue;
			used[w * 2] = 1;
			used[w * 2 + 1] = cutout.Secondary is null ? 0 : 1;
			slash[w] = cutout.Types.Contains( "slash" ) ? 1 : 0;
			SetEllipsoid( attributes, $"InfectedWound{w}", cutout.Primary );
			if ( cutout.Secondary is { } secondary ) SetEllipsoid( attributes, $"InfectedWound{w}S", secondary );
		}
		attributes.Set( "InfectedWounds", used );
		attributes.Set( "InfectedWoundSlash", slash );

		foreach ( var model in _woundModels ) if ( model.IsValid() ) model.Destroy();
		_woundModels.Clear();
		foreach ( var cutout in wounds )
			if ( cutout is not null && LoadModel( cutout.Model ) is { } meat )
				_woundModels.Add( BoneMerged( body, meat, cutout.Model ) );

		if ( !effects ) return;
		foreach ( var entry in new[] { fresh1, fresh2 } )
			if ( Get( entry ) is { } cutout ) Burst( body, cutout );
	}

	Model LoadModel( string name, string folder = "models/infected" )
	{
		var path = $"mount://{MountName}/{folder}/{name}.mdl.vmdl";
		return Sandbox.Mounting.Directory.Get( MountName )?.GetByPath( path ) is null ? null : Model.Load( path );
	}

	/// <summary>The body's _wounded skin, which cuts wounds; picked once, on the first.</summary>
	void Wound( SkinnedModelRenderer body )
	{
		var model = body.Model;
		// A single-skin model (common_patient_male01_l4d2) has no material groups, so no _wounded skin to swap to
		if ( _skinBeforeWounds is not null || model.MaterialGroupCount == 0 ) return;
		_skinBeforeWounds = body.MaterialGroup ?? "";
		var current = Enumerable.Range( 0, model.MaterialGroupCount ).FirstOrDefault( i => model.GetMaterialGroupName( i ) == body.MaterialGroup );
		var names = model.GetMaterials( current ).Select( Stem ).ToArray();
		if ( names.All( n => n.Contains( "_wounded" ) ) ) return;
		static string Wounded( string n ) => n.EndsWith( "_burning", StringComparison.Ordinal ) ? n[..^"_burning".Length] + "_wounded_burning" : n + "_wounded";
		for ( var i = 0; i < model.MaterialGroupCount; i++ )
		{
			var group = model.GetMaterials( i ).Select( Stem ).ToArray();
			if ( group.Length == names.Length && group.Zip( names ).All( x => x.First == Wounded( x.Second ) ) )
			{
				body.MaterialGroup = model.GetMaterialGroupName( i );
				return;
			}
		}
	}

	static string Stem( Material material )
	{
		var name = material?.Name?.Replace( '\\', '/' ) ?? "";
		name = name[(name.LastIndexOf( '/' ) + 1)..];
		var dot = name.IndexOf( '.' );
		return (dot < 0 ? name : name[..dot]).ToLowerInvariant();
	}

	/// <summary>Rows taking a point in the MDL's vertex space to the ellipsoid's own, where its surface is the unit sphere.</summary>
	static void SetEllipsoid( RenderAttributes attributes, string name, Ellipsoid e )
	{
		var forward = e.LookAt.Normal;
		var up = (e.Up - forward * Vector3.Dot( e.Up, forward )).Normal;
		var side = Vector3.Cross( up, forward );
		var center = e.Center;
		Vector4 Row( Vector3 axis, float scale )
		{
			var a = axis / MathF.Max( scale, 0.001f );
			return new Vector4( a.x, a.y, a.z, -Vector3.Dot( a, center ) );
		}
		attributes.Set( name + "X", Row( side, e.Scale.x ) );
		attributes.Set( name + "Y", Row( up, e.Scale.y ) );
		attributes.Set( name + "Z", Row( forward, e.Scale.z ) );
	}

	GameObject BoneMerged( SkinnedModelRenderer body, Model model, string name )
	{
		var go = new GameObject( body.GameObject, true, name ) { NetworkMode = NetworkMode.Never };
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BoneMergeTarget = body;
		return go;
	}

	/// <summary>The wound's gib and its spray, where this peer sees it happen.</summary>
	void Burst( SkinnedModelRenderer body, Cutout cutout )
	{
		// Every listed piece: a half sheds its torso and limbs, a burst head its skull fragments
		foreach ( var name in cutout.Gibs )
			if ( LoadModel( name, "models/infected/limbs" ) is { } gib )
				ThrowGib( body, gib );
		if ( cutout.Particles.Length == 0 ) return;
		var total = cutout.Particles.Sum( p => p.Weight );
		var roll = Game.Random.Float( 0, total );
		var effect = cutout.Particles.First().Name;
		foreach ( var (name, weight) in cutout.Particles )
		{
			effect = name;
			if ( (roll -= weight) <= 0 ) break;
		}
		// No attachment named: from the bone nearest the wound (bind poses share the cutouts' space, the root bone at its origin)
		var parent = string.IsNullOrEmpty( cutout.ParticleAttach ) ? null : body.GetAttachmentObject( cutout.ParticleAttach );
		if ( !parent.IsValid() && body.Model.Bones.AllBones.MinBy( b => b.LocalTransform.Position.DistanceSquared( cutout.Primary.Center ) ) is { } near )
			parent = body.GetBoneObject( near );
		if ( !parent.IsValid() ) parent = body.GameObject;
		MountedEffects.Attach( effect, parent, MountName );
	}

	void ThrowGib( SkinnedModelRenderer body, Model model )
	{
		var go = new GameObject( true, "Infected gib" ) { NetworkMode = NetworkMode.Never };
		go.WorldTransform = body.WorldTransform;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// It starts where the limb was. Only bones with a physics body are posed as the body: an override is fixed in the
		// world, so a bone without one (a head gib's skull, on one root body) would hang there while its piece flies off.
		// A piece on its root body instead puts itself where its deepest bone was in the body.
		var physicsBones = model.Physics?.Parts.Select( p => p.BoneName ).Where( n => !string.IsNullOrEmpty( n ) ).ToHashSet() ?? [];
		if ( physicsBones.Count == 0 && model.Bones.AllBones.LastOrDefault( b => body.Model.Bones.GetBone( b.Name ) is not null ) is { } anchor
			&& body.TryGetBoneTransform( body.Model.Bones.GetBone( anchor.Name ), out var anchored ) )
			go.WorldTransform = anchored.ToWorld( anchor.LocalTransform.ToLocal( global::Transform.Zero ) );
		foreach ( var bone in model.Bones.AllBones )
			if ( physicsBones.Contains( bone.Name ) && body.Model.Bones.GetBone( bone.Name ) is { } source && body.TryGetBoneTransform( source, out var transform ) )
				renderer.SetBoneTransform( bone, transform );
		var physics = go.AddComponent<ModelPhysics>();
		physics.Renderer = renderer;
		physics.Model = model;
		// As client.dll: out from the piece's origin through its mass centre, jittered per axis, times the spread force,
		// plus the hit's force; and a random spin per axis (an angular impulse in degrees)
		go.AddComponent<GibDespawn>();
		var bodies = go.GetComponentsInChildren<Rigidbody>().Where( b => b.PhysicsBody.IsValid() ).ToArray();
		if ( bodies.Length == 0 )
		{
			// A piece whose one physics part is on its root (the head gibs) gets no body from ModelPhysics: a prop's
			physics.Destroy();
			go.AddComponent<ModelCollider>().Model = model;
			bodies = go.AddComponent<Rigidbody>() is { PhysicsBody.IsValid: true } prop ? [prop] : [];
			if ( bodies.Length == 0 ) return;
		}
		var outward = (bodies[0].PhysicsBody.MassCenter - bodies[0].PhysicsBody.Position).Normal;
		float Jitter( float range ) => Game.Random.Float( -range, range );
		var push = HitForce + (outward + new Vector3( Jitter( GibSpreadRandomize ), Jitter( GibSpreadRandomize ), Jitter( GibSpreadRandomize ) )) * GibSpreadForce;
		foreach ( var rigidbody in bodies )
		{
			var spin = new Vector3( Jitter( GibSpreadTorque ), Jitter( GibSpreadTorque ), Jitter( GibSpreadTorque ) );
			rigidbody.PhysicsBody.ApplyAngularImpulse( new Vector3( spin.x.DegreeToRadian(), spin.y.DegreeToRadian(), spin.z.DegreeToRadian() ) );
			rigidbody.ApplyImpulse( push );
		}
	}

	/// <summary>An ellipsoid of a cutout, in the model's own vertex space.</summary>
	sealed record Ellipsoid( Vector3 Center, Vector3 Scale, Vector3 LookAt, Vector3 Up );

	sealed record Cutout( string Model, HashSet<string> Types, int[] HitBoxes, bool Fatal, string[] Gibs, HashSet<string> Exclusions,
		string ParticleAttach, (string Name, float Weight)[] Particles, Ellipsoid Primary, Ellipsoid Secondary,
		string SwingStart, string SwingEnd, bool Back );

	/// <summary>The game's damage cutout scripts, read once per mount and file.</summary>
	static class Cutouts
	{
		static readonly Dictionary<(string, string), IReadOnlyList<Cutout>> _cache = [];

		public static IReadOnlyList<Cutout> For( string mountName, string path )
		{
			if ( _cache.TryGetValue( (mountName, path), out var table ) ) return table;
			var loaded = Load( Sandbox.Mounting.Directory.Get( mountName ), path );
			// A mount still starting up reads nothing: try again next time
			if ( loaded.Count > 0 ) _cache[(mountName, path)] = loaded;
			return loaded;
		}

		static IReadOnlyList<Cutout> Load( Sandbox.Mounting.BaseGameMount mount, string path )
		{
			if ( ReadText( mount, path ) is not { } text ) return [];
			var root = VmtFile.ParseKeyValues( text, path, _ => { }, escapeSequences: false )
				.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "DamageCutoutData", StringComparison.OrdinalIgnoreCase ) );
			// Numbered DamageCutout1..N: the number is the entry the game networks
			return [.. (root?.Children.Where( x => x.IsBlock ) ?? []).Select( Read ).Where( c => c is not null )];
		}

		static string ReadText( Sandbox.Mounting.BaseGameMount mount, string path )
		{
			if ( mount is SourceGameMount source )
			{
				if ( !source.TryOpenContentFile( path, out var stream ) ) return null;
				using ( stream ) return new System.IO.StreamReader( stream ).ReadToEnd();
			}
			// A client that joined a game holds the mounts an earlier load of this code registered, whose type this
			// load can't cast to: ask that mount through the type library
			if ( mount is null || TypeLibrary.GetType( mount.GetType() )?.Methods.FirstOrDefault( m => m.Name == "GetFileBytes" ) is not { } read ) return null;
			try
			{
				return read.InvokeWithReturn<byte[]>( mount, [path] ) is { } bytes ? System.Text.Encoding.UTF8.GetString( bytes ) : null;
			}
			catch ( Exception )
			{
				return null; // no such file in the mount
			}
		}

		static Cutout Read( VmtNode block )
		{
			string Value( string key ) => block.Values.FirstOrDefault( x => x.Key.Equals( key, StringComparison.OrdinalIgnoreCase ) ).Value ?? "";
			static string[] Words( string text ) => text.Split( ' ', '\t' ).Where( w => w.Length > 0 ).ToArray();
			static Vector3 Vector( string text )
			{
				var parts = Words( text ).Select( w => float.TryParse( w, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0 ).ToArray();
				return parts.Length >= 3 ? new Vector3( parts[0], parts[1], parts[2] ) : Vector3.Zero;
			}
			Ellipsoid Shape( string name )
			{
				if ( block.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) is not { } e ) return null;
				string Field( string key ) => e.Values.FirstOrDefault( x => x.Key.Equals( key, StringComparison.OrdinalIgnoreCase ) ).Value ?? "";
				return new Ellipsoid( Vector( Field( "Center" ) ), Vector( Field( "Scale" ) ), Vector( Field( "LookAt" ) ), Vector( Field( "Up" ) ) );
			}
			var model = Value( "Model" ).ToLowerInvariant();
			if ( model.Length == 0 || Shape( "Primary" ) is not { } primary ) return null;
			var effects = Words( Value( "ParticleEffect" ) );
			var particles = Enumerable.Range( 0, effects.Length / 2 ).Select( i => (effects[i * 2],
				float.TryParse( effects[i * 2 + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w ) ? w : 0) ).ToArray();
			return new Cutout( model, [.. Words( Value( "Type" ).ToLowerInvariant() )],
				[.. Words( Value( "HitBoxes" ) ).Select( w => int.TryParse( w, out var i ) ? i : -2 )], Value( "Fatal" ) == "1",
				[.. Words( Value( "Gibs" ).ToLowerInvariant() )], [.. Words( Value( "ExclusionList" ).ToLowerInvariant() )],
				Value( "ParticleAttach" ), particles, primary, Shape( "Secondary" ),
				Value( "SwingStart" ), Value( "SwingEnd" ), Value( "Back" ) == "1" );
		}
	}
}

/// <summary>Removes a thrown gib after z_gib_despawn_time.</summary>
sealed class GibDespawn : Component
{
	TimeUntil _gone = 10;

	protected override void OnUpdate()
	{
		if ( _gone <= 0 ) GameObject.Destroy();
	}
}
