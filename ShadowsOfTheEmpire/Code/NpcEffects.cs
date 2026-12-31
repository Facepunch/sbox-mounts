using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal static partial class NpcFx
{
	internal static Vector3 Scatter( float xy, float z ) =>
		new Vector3( Game.Random.Float( -xy, xy ), Game.Random.Float( -xy, xy ), Game.Random.Float( -z, z ) ) * PcMeshes.Scale;

	internal static Vector4 Gray( float shade, float alpha ) => new Vector4( shade, shade, shade, alpha ) / 255f;

	// Family zero and cue 32 are also used by the DATA17 menu rider.
	internal static void SurfaceHit( Component owner, in DamageInfo hit )
	{
		if ( !EchoEncounter.ImpactNormal( hit, out var normal ) ) return;
		Emit( owner, hit.Position, 1, 0, normal: normal );
		SoundAt( owner, 32, hit.Position, 1, 32700 );
	}

	internal static bool VehicleDamage( Component owner, float health, in DamageInfo hit )
	{
		if ( !Networking.IsHost || health <= 0 || hit.Attacker == owner.GameObject ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return false;
		// OutriderWeapons already detonates its own bolt or missile at this trace.
		if ( !hit.Weapon.IsValid() || !hit.Weapon.GetComponent<Outrider>().IsValid() )
			SurfaceHit( owner, hit );
		return true;
	}

	internal static void Muzzle( Component owner, Vector3 point, float size, float life, bool hoth = false ) =>
		Emit( owner, point, size, life, hoth ? 3 : 0, hoth, rejectBusy: true );

	internal static void Emit( Component owner, Vector3 point, float size, float life, int family = 0,
		bool hoth = false, Vector4 tint = default, Vector3 velocity = default, float fade = 1, Vector3 normal = default, bool rejectBusy = false )
	{
		if ( !Networking.IsHost || !owner.IsValid() ) return;
		Show( owner, point, size, life, family, hoth, tint, velocity, fade, normal, rejectBusy );
		if ( owner.GameObject.Network.Active )
			EchoEncounter.RemoteExpl( owner.Id, point, size, life, family, hoth, tint, velocity, fade, normal, rejectBusy );
	}

	internal static void Show( Component owner, Vector3 point, float size, float life, int family,
		bool hoth, Vector4 tint, Vector3 velocity, float fade, Vector3 normal, bool rejectBusy )
	{
		if ( !hoth && family == 0 )
		{
			EchoEncounter.ForScene( owner.Scene )?.ActorFlash( point, normal, size, life, tint, fade, rejectBusy );
			return;
		}
		var pool = owner.Scene.GetAllComponents<NpcEffects>().FirstOrDefault();
		if ( !pool.IsValid() )
		{
			var root = owner.Scene.CreateObject( true );
			root.Name = "SOTE Expl";
			root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			pool = root.AddComponent<NpcEffects>();
		}
		pool.StartFlash( point, size, life, hoth ? family : 4, tint, velocity, fade, normal, rejectBusy );
	}

	internal struct Flash
	{
		internal ModelRenderer Renderer;
		internal float TimeLeft;
		internal int Family;
		GameObject attachment;
		Transform local;
		bool billboard, first;
		Vector4 tint;
		Vector3 velocity;
		float fade, elapsed, interval;

		internal void Begin( GameObject parent, Model[] frames, Vector3 point, Vector3 normal, float size, int family,
			GameObject follow, float life, Vector4 color, Vector3 motion, float decay )
		{
			if ( !Renderer.IsValid() )
			{
				var obj = new GameObject( parent, true, "Expl" );
				obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				Renderer = obj.AddComponent<ModelRenderer>();
			}
			Family = family;
			TimeLeft = life > 0 ? life : frames.Length * .05f;
			// 48B770 spreads the sequence across the requested life. 48AFC0
			// changes life alone, leaving the frame interval at 50 ms.
			first = true;
			interval = life > 0 && color != default ? life / frames.Length : .05f;
			velocity = motion;
			elapsed = 0;
			fade = decay;
			tint = color == default ? new Vector4( 1, 1, 1, 1 ) : color;
			Renderer.WorldPosition = point;
			Renderer.WorldScale = Vector3.One * size;
			billboard = normal.LengthSquared == 0;
			Orient( normal );
			attachment = follow;
			if ( follow.IsValid() ) local = follow.WorldTransform.ToLocal( Renderer.WorldTransform );
			Renderer.Model = frames[^1];
			Renderer.Transform.ClearInterpolation();
			Renderer.Enabled = true;
			Renderer.SceneObject?.Attributes.Set( "SoteExhaust", tint );
		}

		void Orient( Vector3 normal )
		{
			if ( billboard && Renderer.Scene.Camera.IsValid() ) normal = Renderer.Scene.Camera.WorldPosition - Renderer.WorldPosition;
			if ( normal.LengthSquared > 0 ) Renderer.WorldRotation = Rotation.LookAt( normal ) * Rotation.FromYaw( -90 );
		}

		internal void Tick( Model[] frames, float dt )
		{
			TimeLeft -= dt;
			if ( TimeLeft <= 0 || frames == null || !Renderer.IsValid() )
			{
				TimeLeft = 0;
				attachment = null;
				if ( Renderer.IsValid() )
				{
					Renderer.Enabled = false;
					Renderer.Model = null;
				}
				return;
			}
			if ( attachment.IsValid() ) Renderer.WorldTransform = attachment.WorldTransform.ToWorld( local );
			// State 2 skips physics and fade on the first update (48C9BB, 48CB5A).
			if ( !first && (velocity.LengthSquared > 0 || fade < 1) )
			{
				elapsed += dt;
				while ( elapsed >= .02f )
				{
					elapsed -= .02f;
					if ( velocity.LengthSquared > 0 )
					{
						// 48C783 passes a null region into +6C, skipping 48CAC5.
						Renderer.WorldPosition += velocity * (.02f * PcMeshes.Scale);
						velocity += Vector3.Down * 1.25f;
					}
					if ( fade < 1 ) tint.w = (int)(tint.w * 255 * fade) / 255f;
				}
			}
			first = false;
			if ( billboard ) Orient( default );
			Renderer.Model = frames[(int)(TimeLeft / interval) % frames.Length];
			Renderer.SceneObject?.Attributes.Set( "SoteExhaust", tint );
		}
	}
}

// DATA03 has four 30-slot groups. DATA04 group one has 12.
// Only allocate a group on first use. The foot group zero cursor belongs to EchoEncounter.
public sealed class NpcEffects : Component
{
	readonly NpcFx.Flash[][] groups = new NpcFx.Flash[5][];
	readonly int[] cursor = new int[5];
	SpeederAssets assets;
	WeaponBank weapons;

	Model[] Frames( int group ) => group == 4 ? weapons?.Effects?[1] : assets?.Expl?[group];

	internal void StartFlash( Vector3 point, float size, float life, int group, Vector4 tint, Vector3 velocity, float fade, Vector3 normal, bool rejectBusy )
	{
		if ( group == 4 )
		{
			if ( weapons?.Effects == null ) weapons = WeaponBank.Current;
		}
		else if ( assets?.Expl == null ) assets = SpeederAssets.Current();
		var frames = Frames( group );
		if ( frames == null ) return;
		var slots = groups[group] ??= new NpcFx.Flash[group == 4 ? 12 : 30];
		ref var slot = ref slots[cursor[group]];
		if ( rejectBusy && slot.TimeLeft > 0 ) return;
		cursor[group] = (cursor[group] + 1) % slots.Length;
		slot.Begin( GameObject, frames, point, normal, size, group, null, life, tint, velocity, fade );
	}

	protected override void OnFixedUpdate()
	{
		bool live = false;
		for ( int i = 0; i < groups.Length; ++i )
		{
			if ( groups[i] is not {} slots ) continue;
			var frames = Frames( i );
			for ( int j = 0; j < slots.Length; ++j )
			{
				if ( slots[j].TimeLeft <= 0 ) continue;
				slots[j].Tick( frames, Time.Delta );
				live |= slots[j].TimeLeft > 0;
			}
		}
		if ( !live ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		Array.Clear( groups );
		weapons = null;
		assets = null;
	}
}

public sealed partial class EchoEncounter
{
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void RemoteExpl( Guid id, Vector3 point, float size, float life, int family,
		bool hoth, Vector4 tint, Vector3 velocity, float fade, Vector3 normal, bool rejectBusy )
	{
		if ( RemoteSource( id ) is {} owner ) NpcFx.Show( owner, point, size, life, family, hoth, tint, velocity, fade, normal, rejectBusy );
	}

	internal void ActorFlash( Vector3 point, Vector3 normal, float size, float life, Vector4 tint, float fade, bool rejectBusy )
	{
		if ( Impacts == null || rejectBusy && flashes[flashIndex].TimeLeft > 0 ) return;
		flashes[flashIndex].Begin( GameObject, Impacts, point, normal, size, 0, null, life, tint, default, fade );
		flashIndex = (flashIndex + 1) % flashes.Length;
	}
}
