using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's smart ammo (the Smart Pistol), as client.dll runs its lock updates and
/// sh_smart_ammo.gnut fires it.
/// <para>
/// Locking: enemy NPCs within smart_ammo_search_distance, within smart_ammo_search_angle of the view and in sight of their aim
/// point (the HEADSHOT attachment, SMART_AMMO_AI_AIM_ATTACHMENT) take a slot, a new one at most every smart_ammo_new_target_delay.
/// While seen, up to smart_ammo_max_targets of them gain dt / targeting time of lock each frame, the time lerped from
/// targeting_time_min to max (the _npc ones for NPCs) by distance over the search distance; a target needs
/// ceil(max health / (damage_near_value * smart_ammo_target_npc_lock_factor)) locks, at most smart_ammo_max_targeted_burst.
/// Out of sight for smart_ammo_unlock_debounce_time, a target loses all its locks over the same lerp run backwards.
/// </para>
/// <para>
/// Firing: a pull with full locks fires a burst, one round per full lock (up to the burst cap) at the fire rate, each straight at
/// its target's aim point; then every lock clears (SmartAmmo_SetUnlockAfterBurst). Without locks it fires as a normal pistol.
/// </para>
/// </summary>
public sealed partial class Firearm
{
	sealed class SmartLock
	{
		public BaseNpc Target;
		public float Fraction, Previous;
		public bool Visible;
		public float Unseen;
	}

	/// <summary>Slots client.dll keeps per weapon.</summary>
	const int SmartSlots = 8;

	readonly List<SmartLock> _smartLocks = [];

	/// <summary>A target has at least one full lock, so a pull now fires smart rounds.</summary>
	bool SmartLocked => _smartLocks.Any( x => x.Fraction >= 1 && x.Target.IsValid() );
	readonly Queue<BaseNpc> _smartShots = new();
	float _sinceSmartTarget = float.MaxValue;
	MilesPlayer.Voices _smartLoop;

	void UpdateSmartAmmo( WeaponScriptData script )
	{
		if ( script.SmartAmmo is not { } smart ) return;
		if ( !LocalPlayer || !IsActive || IsReloading || PuttingAway || !HasPrimaryAmmo() || Scene.Camera is not { } camera )
		{
			ClearSmartAmmo();
			return;
		}
		var dt = Time.Delta;
		_sinceSmartTarget += dt;
		var eye = camera.WorldPosition;
		var forward = camera.WorldRotation.Forward;
		var cone = MathF.Cos( smart.SearchAngle.DegreeToRadian() );

		foreach ( var slot in _smartLocks ) slot.Visible = false;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc.Health <= 0 || npc.GetDisposition( Owner.GameObject ) is not (Disposition.Hostile or Disposition.Fearful) ) continue;
			var point = AimPoint( npc );
			var to = point - eye;
			if ( to.Length > smart.SearchDistance || Vector3.Dot( to.Normal, forward ) < cone ) continue;
			var tr = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "ragdoll" ).Run();
			if ( tr.Hit && tr.GameObject?.Components.GetInAncestorsOrSelf<BaseNpc>() != npc ) continue;
			var slot = _smartLocks.Find( x => x.Target == npc );
			if ( slot is null )
			{
				if ( _smartLocks.Count >= SmartSlots || _sinceSmartTarget < smart.NewTargetDelay ) continue;
				// TARGET_SET_FRACTION: a new target, not yet any lock.
				_smartLocks.Add( slot = new SmartLock { Target = npc, Fraction = 0.0001f } );
				_sinceSmartTarget = 0;
			}
			slot.Visible = true;
		}

		var growing = 0;
		var acquiring = false;
		var damage = script.PlayerDamage ?? Ballistics.Damage;
		foreach ( var slot in _smartLocks.ToList() )
		{
			if ( !slot.Target.IsValid() || slot.Target.Health <= 0 )
			{
				_smartLocks.Remove( slot );
				continue;
			}
			var max = MaxLocks( slot.Target, smart, damage );
			var time = TargetingTime( slot.Target, smart, eye );
			slot.Previous = slot.Fraction;
			if ( slot.Visible && (smart.MaxTargets < 2 || growing < smart.MaxTargets) )
			{
				growing++;
				slot.Unseen = 0;
				slot.Fraction = Math.Clamp( slot.Fraction + dt / time, 0, max );
			}
			else if ( (slot.Unseen += dt) > smart.UnlockDebounce )
				slot.Fraction = Math.Clamp( slot.Fraction - dt / (DecayTime( slot.Target, smart, eye ) / max), 0, max );
			if ( MathF.Floor( slot.Fraction ) > MathF.Floor( slot.Previous ) && (slot.Fraction >= max ? smart.ConfirmedSound : smart.ConfirmingSound) is { Length: > 0 } locked )
				MilesPlayer.Play( locked, GameObject, world: false );
			acquiring |= slot.Fraction > slot.Previous && slot.Fraction < max;
			if ( slot.Fraction <= 0 && !slot.Visible ) _smartLocks.Remove( slot );
		}

		if ( acquiring && _smartLoop is null && smart.AcquiringLoop is { Length: > 0 } loop )
			_smartLoop = MilesPlayer.Play( loop, GameObject, world: false );
		else if ( !acquiring ) StopSmartLoop();
	}

	/// <summary>
	/// SmartAmmo_FireWeapon at the pull: the targets with full locks, each once per full lock, up to the burst cap, as a burst at
	/// the fire rate with burst_fire_delay after it. With none it fires a single unlocked round.
	/// </summary>
	void PullSmartTrigger( WeaponScriptData script )
	{
		if ( script.SmartAmmo is not { } smart || !LocalPlayer ) return;
		var cap = smart.MaxTargetedBurst > 0 ? smart.MaxTargetedBurst : int.MaxValue;
		var rounds = UsesPrimaryClip ? Math.Max( Clip1, 0 ) : UsesAmmo ? Math.Max( Ammo1, 0 ) : int.MaxValue;
		var roundsPerShot = Math.Max( 1, script.AmmoPerShot );
		var availableShots = rounds / roundsPerShot;
		var queueLimit = Math.Min( cap, availableShots );
		if ( queueLimit <= 0 ) return;
		foreach ( var slot in _smartLocks.Where( x => x.Fraction >= 1 && x.Target.IsValid() ) )
			for ( var i = 0; i < (int)MathF.Floor( slot.Fraction ) && _smartShots.Count < queueLimit; i++ )
				_smartShots.Enqueue( slot.Target );
		var interval = script.CycleTime ?? PrimaryDelay;
		BurstMode = _smartShots.Count > 1;
		if ( BurstMode )
			Burst = new BurstSettings( _smartShots.Count, interval, (_smartShots.Count - 1) * interval + script.BurstDelay );
	}

	/// <summary>A queued smart round goes straight at its target's aim point; the last one of the burst clears every lock.</summary>
	SceneTraceResult[] SmartShot()
	{
		if ( !_smartShots.TryDequeue( out var target ) ) return null;
		if ( _smartShots.Count == 0 ) ClearSmartAmmo();
		if ( !target.IsValid() ) return [default];
		var start = AimRay.Position;
		var to = AimPoint( target ) - start;
		var hit = BulletTrace( new Ray( start, to.Normal ), Ballistics.Range, Ballistics.Radius ).Run();
		if ( hit.Hit )
			ShootBullet( hit, ImpactDamage( hit, hit.Distance, DamageSnapshot( Script ) ), Ballistics.Force );
		return [hit];
	}

	void ClearSmartAmmo()
	{
		_smartLocks.Clear();
		_smartShots.Clear();
		if ( LocalPlayer && Script?.SmartAmmo is not null ) BurstMode = false;
		StopSmartLoop();
	}

	void StopSmartLoop()
	{
		_smartLoop?.Stop();
		_smartLoop = null;
	}

	/// <summary>SmartAmmo_GetAimAttachment: HEADSHOT on AI.</summary>
	static Vector3 AimPoint( BaseNpc npc ) =>
		npc.Renderer?.GetAttachment( "HEADSHOT" )?.Position ?? npc.WorldPosition + Vector3.Up * 60;

	/// <summary>SmartAmmo_GetTargetMaxLocks for a normal-armour NPC.</summary>
	static float MaxLocks( BaseNpc npc, WeaponScriptData.SmartAmmoSettings smart, float damage )
	{
		var cap = smart.MaxTargetedBurst > 0 ? smart.MaxTargetedBurst : Math.Max( 1, smart.MaxTargets );
		var locks = smart.MaxLocksNormal >= 0 ? smart.MaxLocksNormal
			: MathF.Ceiling( (npc.MaxHealth > 0 ? npc.MaxHealth : npc.Health) / Math.Max( 1, damage * smart.NpcLockFactor ) );
		return Math.Min( Math.Max( locks, 1 ), cap );
	}

	/// <summary>SmartAmmo_GetTargetingTime: min to max over the search distance, the _npc times for NPCs.</summary>
	static float TargetingTime( BaseNpc npc, WeaponScriptData.SmartAmmoSettings smart, Vector3 eye )
	{
		var (min, max) = NpcTimes( smart );
		var low = Math.Min( min, max );
		if ( low == max ) return Math.Max( low, 0.001f );
		var t = smart.SearchDistance > 0 ? Math.Clamp( npc.WorldPosition.Distance( eye ) / smart.SearchDistance, 0, 1 ) : 1;
		return Math.Max( low + (max - low) * t, 0.001f );
	}

	/// <summary>The unlock time: the same times run from max close up to min at the search distance.</summary>
	static float DecayTime( BaseNpc npc, WeaponScriptData.SmartAmmoSettings smart, Vector3 eye )
	{
		var (min, max) = NpcTimes( smart );
		var low = Math.Min( min, max );
		var t = smart.SearchDistance > 0 ? Math.Clamp( npc.WorldPosition.Distance( eye ) / smart.SearchDistance, 0, 1 ) : 1;
		return Math.Max( (low - max) * t + max, 0.001f );
	}

	static (float Min, float Max) NpcTimes( WeaponScriptData.SmartAmmoSettings smart ) =>
		(smart.NpcTimeMin >= 0 ? smart.NpcTimeMin : smart.TimeMin, smart.NpcTimeMax >= 0 ? smart.NpcTimeMax : smart.TimeMax);

	// The lock HUD: per lock, target rings and a line from the gun's SMART_LASER to the aim point.
	static readonly Color RingLocking = Color.FromBytes( 255, 182, 55, 128 ), RingLocked = Color.FromBytes( 255, 58, 12, 128 );
	static readonly Color LineLocking = Color.FromBytes( 153, 190, 246, 128 ), LineLocked = Color.FromBytes( 255, 20, 20, 255 );
	static readonly Dictionary<string, Texture> Rings = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every full lock draws its rings settled on the target and a steady line; the lock in progress draws its three rings flying
	/// in from 120 degrees apart and shrinking as it fills, fading in, and while it grows a line that shakes less as it fills.
	/// Targets needing more than one lock use the _pilot rings at half size, their first locks set around the aim point. Rings
	/// and lines turn red once the target is fully locked or its full locks would kill it.
	/// </summary>
	void DrawSmartAmmo( Painter painter, CameraComponent camera )
	{
		if ( Script?.SmartAmmo is not { } smart || _smartLocks.Count == 0 ) return;
		var damage = Script.PlayerDamage ?? Ballistics.Damage;
		var view = WeaponModel as ViewModel;
		var laser = view?.Renderer?.GetAttachment( "SMART_LASER" )?.Position ?? view?.Renderer?.GetAttachment( "muzzle_flash" )?.Position;
		foreach ( var slot in _smartLocks )
		{
			if ( !slot.Target.IsValid() ) continue;
			var max = MaxLocks( slot.Target, smart, damage );
			var full = (int)MathF.Floor( slot.Fraction );
			var partial = Math.Clamp( slot.Fraction - full, 0, 1 );
			var red = slot.Fraction >= max || slot.Target.Health <= full * damage;
			var (ring, line) = red ? (RingLocked, LineLocked) : (RingLocking, LineLocking);
			var locks = (int)max;
			for ( var i = 0; i < Math.Min( full, locks ); i++ )
			{
				var at = LockPoint( slot.Target, camera, i, locks );
				if ( smart.DrawLines && laser is { } from ) Line( painter, camera, from, at, line, 0, 0 );
				Ring( painter, camera, at, ring, 1, locks );
			}
			if ( partial <= 0 || full >= locks ) continue;
			var next = LockPoint( slot.Target, camera, full, locks );
			if ( smart.DrawLines && laser is { } start && slot.Fraction >= slot.Previous )
				Line( painter, camera, start, next, line, (1 - partial) * 40, (1 - partial) * 20 );
			Ring( painter, camera, next, ring, partial, locks );
		}
	}

	/// <summary>A lock's point: the aim point, or with several locks the first ones in a square 6 by 12 units around it.</summary>
	static Vector3 LockPoint( BaseNpc npc, CameraComponent camera, int index, int locks )
	{
		var at = AimPoint( npc );
		if ( locks < 2 || index >= locks - 1 ) return at;
		var right = camera.WorldRotation.Right * 3;
		return index switch
		{
			0 => at + right + Vector3.Up * 6,
			1 => at - right + Vector3.Up * 6,
			2 => at + right - Vector3.Up * 6,
			3 => at - right - Vector3.Up * 6,
			_ => at,
		};
	}

	/// <summary>The lock rings: front, mid and back, each 50 units (scaled with the screen) and 1 to 6 times that.</summary>
	void Ring( Painter painter, CameraComponent camera, Vector3 at, Color color, float fraction, int locks )
	{
		var screen = camera.PointToScreenPixels( at, out var behind );
		if ( behind ) return;
		var unit = Screen.Height / 480f;
		var away = 1 - Math.Clamp( fraction, 0, 1 );
		var size = 50 * unit * (away * 5 + 1) * (locks > 1 ? 0.5f : 1);
		var offset = away * away * 100 * Screen.Height / 1080f;
		ReadOnlySpan<Vector2> directions = [new( 0.866f, 0.5f ), new( -0.866f, 0.5f ), new( 0, -1 )];
		ReadOnlySpan<string> parts = ["front", "mid", "back"];
		for ( var i = 0; i < 3; i++ )
		{
			if ( RingTexture( $"target_ring_{parts[i]}{(locks > 1 ? "_pilot" : "")}" ) is not { } texture ) continue;
			var center = screen + directions[i] * offset;
			painter.Texture( texture, new Rect( center - size * 0.5f, size ), color.WithAlpha( color.a * fraction ) );
		}
	}

	/// <summary>
	/// The lock line: ten points from the gun to the lock along a curve that leaves the gun ahead (its spline's first point is
	/// behind the gun by twice the distance, sampled at the square of the step), the end shaken by up to the given distances.
	/// </summary>
	static void Line( Painter painter, CameraComponent camera, Vector3 from, Vector3 to, Color color, float sideways, float upwards )
	{
		var rotation = camera.WorldRotation;
		to += rotation.Right * Random.Shared.Float( -sideways, sideways ) + rotation.Up * Random.Shared.Float( -upwards, upwards );
		var distance = from.Distance( to );
		var before = from - rotation.Forward * distance * 2;
		var after = to + (to - from);
		const int Points = 10;
		var previous = camera.PointToScreenPixels( from, out var behind );
		using var scope = painter.Scope();
		painter.Stroke = Stroke.Solid( color, Math.Max( 1, Screen.Height / 1080f * 2 ) );
		painter.Fill = Fill.None;
		for ( var i = 1; i < Points; i++ )
		{
			var t = (float)i / (Points - 1);
			t *= t;
			var point = 0.5f * (2 * from + (to - before) * t + (2 * before - 5 * from + 4 * to - after) * t * t + (3 * from - before - 3 * to + after) * t * t * t);
			var next = camera.PointToScreenPixels( point, out var nextBehind );
			if ( !behind && !nextBehind ) painter.Line( previous, next );
			(previous, behind) = (next, nextBehind);
		}
	}

	/// <summary>materials/vgui/hud/weapons/*.vtf from the game's VPKs, which the mount doesn't register as textures.</summary>
	Texture RingTexture( string name ) => RingTextureOf( ContentMount, name );

	static Texture RingTextureOf( SourceGameMount mount, string name )
	{
		if ( Rings.TryGetValue( name, out var texture ) ) return texture;
		texture = null;
		if ( mount is not null && mount.TryOpenContentFile( $"materials/vgui/hud/weapons/{name}.vtf", out var stream ) )
		{
			using ( stream )
				texture = TextureLoader.CreateTexture( new VtfFile( stream ), name, 0 );
		}
		return Rings[name] = texture;
	}
}
