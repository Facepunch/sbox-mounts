using GoldSrc.Maps;

namespace GoldSrc.BrutalHalfLife;

public sealed partial class BrutalVortigaunt
{
	[Property, Hide] public string TeleportSprite { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( PhaseChanged ) )]
	internal bool PhasedOut { get; private set; }

	RenderAppearance _phaseAppearance;
	BoxCollider _phaseHull;
	bool _originalTrigger;
	Rigidbody _phaseBody;
	bool _originalGravity;
	ModelHitboxes _phaseHitboxes;
	ModelRenderer.ShadowRenderType _originalShadows;
	Color _originalTint;
	bool _hadHitboxes;
	bool _phaseApplied;
	TimeUntil _nextPhaseCover;

	internal override IEnumerable<StudioSequence> ExtraSequences => [.. base.ExtraSequences, Find( "teleport" )];

	internal override void HandleActionEvent( int id )
	{
		if ( id != 10 )
		{
			base.HandleActionEvent( id );
			return;
		}
		if ( PhasedOut ) return;
		PhasedOut = true;
		PlayPhaseEffect();
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		if ( PhasedOut && damage.AcceptedDamage > 0 )
		{
			PhasedOut = false;
			PlayPhaseEffect();
		}
		base.OnDamaged( damage );
	}

	internal override void Engage( GameObject target )
	{
		if ( !PhasedOut )
		{
			base.Engage( target );
			return;
		}

		if ( !Movement.IsValid() || Movement.IsMoving || _nextPhaseCover > 0 ) return;
		_nextPhaseCover = 0.5f;
		if ( FindCover( TargetEyePosition( target ), target, false ) is { } point )
			Movement.MoveTo( point, 8, Definition.Speed );
	}

	void PlayPhaseEffect()
	{
		EmitSound( "debris/beamstart2.wav", WorldPosition, Game.Random.Float( 0.8f, 1 ),
			Game.Random.Int( 96, 108 ) / 100f, attenuation: 0.8f );

		var actor = GetComponent<Monster>();
		if ( actor?.Map.IsValid() != true || string.IsNullOrEmpty( TeleportSprite ) ) return;
		var targets = actor.Map.FindAll( TeleportSprite ).ToArray();
		if ( targets.FirstOrDefault() is { } sprite ) sprite.WorldPosition = HullCenter;
		foreach ( var target in targets )
			target.Use( GameObject, actor, (int)UseType.On, 0 );
	}

	void PhaseChanged( bool before, bool after ) => ApplyPhaseAppearance( after );

	void ApplyPhaseAppearance( bool phased )
	{
		if ( !Renderer.IsValid() || Renderer.Model?.IsValid() != true || phased == _phaseApplied ) return;
		_phaseApplied = phased;
		if ( phased )
		{
			_originalTint = Renderer.Tint;
			_phaseAppearance = GameObject.AddComponent<RenderAppearance>();
			_phaseAppearance.Renderers = [Renderer];
			_phaseAppearance.CaptureMaterials();
			_phaseAppearance.RenderMode = 5;
			_phaseAppearance.RenderAmount = 255;
			_phaseAppearance.UpdateRenderer();

			_originalShadows = Renderer.RenderType;
			Renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			_phaseHull = GetComponentInChildren<BoxCollider>();
			if ( _phaseHull.IsValid() )
			{
				_originalTrigger = _phaseHull.IsTrigger;
				_phaseHull.IsTrigger = true;
			}
			_phaseBody = GetComponent<Rigidbody>();
			if ( _phaseBody.IsValid() )
			{
				_originalGravity = _phaseBody.Gravity;
				_phaseBody.Gravity = false;
				if ( Networking.IsHost ) _phaseBody.Velocity = Vector3.Zero;
			}
			_phaseHitboxes = Renderer.GetComponent<ModelHitboxes>();
			_hadHitboxes = _phaseHitboxes is { Enabled: true };
			if ( _hadHitboxes ) _phaseHitboxes.Enabled = false;
		}
		else
		{
			if ( _phaseAppearance.IsValid() )
			{
				_phaseAppearance.Enabled = false;
				_phaseAppearance.Destroy();
			}
			Renderer.Tint = _originalTint;
			Renderer.RenderType = _originalShadows;
			if ( _phaseHull.IsValid() ) _phaseHull.IsTrigger = _originalTrigger;
			if ( _phaseBody.IsValid() ) _phaseBody.Gravity = _originalGravity;
			if ( _hadHitboxes && _phaseHitboxes.IsValid() ) _phaseHitboxes.Enabled = true;
		}
	}
}
