using Sandbox.Rendering;

namespace Source1.Bgt;

public sealed class ArmourPill : Pill
{
	protected override void Apply( GameObject target )
	{
		var wearer = target.GetComponents<IDamageable>().FirstOrDefault( x => x.MaxArmour > 0 );
		if ( wearer is null ) return;
		wearer.Armour = System.MathF.Max( wearer.Armour, System.MathF.Min( 100, wearer.MaxArmour ) );

		var shield = target.GetComponent<BodyArmour>();
		if ( shield.IsValid() ) shield.Activate( wearer );
		else
		{
			shield = target.AddComponent<BodyArmour>();
			shield.Activate( wearer );
			target.Network.Refresh( shield );
		}
	}
}

[Hide]
public sealed class BodyArmour : Component, Component.IDamageable.IEvents
{
	[Sync( SyncFlags.FromHost )] bool Protected { get; set; }
	IDamageable _wearer;
	SoundHandle _loop;
	bool _playing;
	float _beforeHit;
	CameraComponent _camera;
	CommandList _bodyOutline, _handOutline;
	Material _bodyMaterial, _handMaterial;

	internal void Activate( IDamageable wearer )
	{
		_wearer = wearer;
		Protected = true;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Protected )
		{
			_wearer ??= GetComponents<IDamageable>().FirstOrDefault( x => x.MaxArmour > 0 );
			if ( _wearer is null || _wearer.Armour <= 0 ) Protected = false;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( Protected ) DrawOutline();
		if ( _playing == Protected ) return;
		_playing = Protected;
		if ( Protected ) _loop = Play( "Use" );
		else { ClearOutline(); _loop?.Stop(); Play( "Stop" ); }
	}

	void DrawOutline()
	{
		var camera = Scene.Camera;
		if ( _camera != camera )
		{
			ClearOutline();
			if ( !camera.IsValid() ) return;
			_camera = camera;
			_bodyOutline ??= new( "Body armour" );
			_handOutline ??= new( "Body armour viewmodel" );
			camera.AddCommandList( _bodyOutline, Stage.AfterTransparent, 0 );
			camera.AddCommandList( _handOutline, Stage.AfterViewmodel, 0 );
		}
		if ( !camera.IsValid() ) return;
		_bodyOutline.Reset();
		_handOutline.Reset();
		if ( GetComponent<PlayerController>() is not { } player ) return;
		if ( (player.IsProxy || player.ThirdPerson) && player.Renderer.IsValid() )
		{
			_bodyMaterial ??= Material.Load( "mount://bgt/materials/models/player/outline_body_armour_player.vmt.vmat" );
			foreach ( var renderer in player.Renderer.GetComponentsInChildren<ModelRenderer>() )
				_bodyOutline.DrawRenderer( renderer, new() { Material = _bodyMaterial } );
		}
		else if ( !player.IsProxy && GetComponent<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon { ViewModel: { IsValid: true } view } )
		{
			_handMaterial ??= Material.Load( "mount://bgt/materials/models/weapons/hands/outline_body_armour_hands.vmt.vmat" );
			foreach ( var renderer in view.GetComponentsInChildren<ModelRenderer>() )
				_handOutline.DrawRenderer( renderer, new() { Material = _handMaterial } );
		}
	}

	void ClearOutline()
	{
		if ( _camera.IsValid() )
		{
			_camera.RemoveCommandList( _bodyOutline );
			_camera.RemoveCommandList( _handOutline );
		}
		_camera = null;
	}

	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( Protected && hit.Victim == GameObject ) _beforeHit = _wearer?.Armour ?? 0;
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Protected || hit.Victim != GameObject || _wearer is null || _wearer.Armour >= _beforeHit ) return;
		var damage = hit.DamageInfo;
		if ( !damage.Tags.Contains( "sonic" ) && !damage.Tags.Contains( "plasma" ) )
			Protect( damage.Position, damage.Hitbox is not null || damage.Tags.Contains( "bullet" ) );
		if ( _wearer.Armour <= 0 ) Protected = false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Protect( Vector3 point, bool impact )
	{
		if ( Application.IsDedicatedServer ) return;
		Play( "Protect" );
		if ( impact ) MountedEffects.Spawn( "bodyarmour_impact", new Transform( point ), "bgt" );
	}

	SoundHandle Play( string suffix ) => Sounds.Sound( $"Aid_BodyArmour.{suffix}", "bgt" ) is { } sound
		? GameObject.PlaySound( sound ) : null;

	protected override void OnDisabled()
	{
		ClearOutline();
		_loop?.Stop();
		_playing = false;
	}
}
