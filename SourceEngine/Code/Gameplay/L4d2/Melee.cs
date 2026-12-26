namespace Source1.L4d2;

internal sealed class WeaponData( VmtParameters script, IReadOnlyDictionary<string, string> arms )
	: L4d.WeaponData( script, arms, "Coach" )
{
	public Melee.Swing[] MeleeSwings { get; init; }
	public string MeleeIdle { get; init; }
	public string MeleeCrouch { get; init; }
	public string MeleeShove { get; init; }
	public bool DealsClubDamage { get; init; }
	/// <summary>The script's damage_flags: DMG_SLASH (4) cuts dismember and slash wounds, DMG_CLUB (128) only blunt ones.</summary>
	public int MeleeDamageFlags { get; init; }
	/// <summary>The script's decapitates: a hit may cut a decapitate wound.</summary>
	public bool Decapitates { get; init; }
}

public sealed class Melee : MeleeWeapon
{
	internal sealed record Swing( string Activity, string StartDirection, string EndDirection, float StartTime, float EndTime, string BodyIdleAttack, string BodyMovingAttack );

	Swing _swing;

	/// <summary>The swing being traced, whose compass directions pick a slash wound.</summary>
	internal Swing CurrentSwing => _swing;

	internal int DamageFlags => (Setup.Data as WeaponData)?.MeleeDamageFlags ?? 0;
	internal bool Decapitates => Setup.Data is WeaponData { Decapitates: true };
	Model _swingModel;
	SourceModelSequenceData[][] _swingClips;
	TimeSince _swingAge;
	int _nextSwing, _nextTrace;
	readonly HashSet<GameObject> _struck = [];

	public override void PrimaryAttack()
	{
		if ( Setup.Data is not WeaponData { MeleeSwings: { Length: > 0 } swings } )
		{
			base.PrimaryAttack();
			return;
		}

		var index = _nextSwing % swings.Length;
		_swing = swings[index];
		_nextSwing = (_nextSwing + 1) % swings.Length;
		_swingAge = 0;
		_nextTrace = 0;
		_struck.Clear();
		var model = Setup.ViewModel;
		string clip = null;
		if ( model.IsValid() )
		{
			if ( _swingClips is null || _swingModel != model )
			{
				_swingModel = model;
				_swingClips = swings.Select( swing => ActionVariants( model, swing.Activity ) ).ToArray();
			}
			clip = ModelSequences.Pick( _swingClips[index], System.Random.Shared );
		}
		var duration = clip is null ? 0 : WeaponClips.Duration( model, clip );
		SetNextPrimaryFire( duration > 0 ? duration : SwingDelay );
		PlaySwing( index, clip, System.Random.Shared.Next( 100000 ), AimRay );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlaySwing( int index, string clip, int variation, Ray aim )
	{
		Holder?.Renderer?.Animation.Parameters.TrySet( "variation_seed", (float)variation );
		Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_attack", HumanHoldGraph.ComboAttackVariant( index ) );
		if ( WeaponModel is WeaponViewModel view ) view.SwingClip = clip;
		OnShootEffects( new ShotEffect( aim.Project( Range ), false, default, null, null, aim.Position ) );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( _swing is null || _swingAge < _swing.StartTime ) return;

		// Advance through every part of the arc crossed this frame, including on a slow client.
		const int segments = 24;
		var duration = _swing.EndTime - _swing.StartTime;
		var progress = duration > 0 ? ((_swingAge - _swing.StartTime) / duration).Clamp( 0, 1 ) : 1;
		var eye = Owner.EyeTransform;
		var start = Direction( _swing.StartDirection );
		var end = Direction( _swing.EndDirection );
		while ( _nextTrace <= progress * segments )
		{
			var t = (float)_nextTrace++ / segments;
			var offset = Vector3.Lerp( start, end, t );
			var aim = new Ray( eye.Position, eye.Rotation * (Vector3.Forward + offset).Normal );
			var hit = Scene.Trace.Ray( aim, Range ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).Run();
			if ( hit.Hit && _struck.Add( hit.GameObject ) ) ResolveSwing( aim, hit, true );
		}
		if ( _nextTrace > segments ) _swing = null;
	}

	static Vector3 Direction( string direction )
	{
		if ( string.IsNullOrEmpty( direction ) ) return Vector3.Zero;
		var side = direction.Contains( 'E' ) ? Vector3.Right : direction.Contains( 'W' ) ? Vector3.Left : Vector3.Zero;
		var vertical = direction.Contains( 'N' ) ? Vector3.Up : direction.Contains( 'S' ) ? Vector3.Down : Vector3.Zero;
		return (side + vertical).Normal;
	}

	protected override void OnHolstered()
	{
		_swing = null;
		_nextSwing = 0;
		base.OnHolstered();
	}

	protected override float DamageToProp( Prop prop )
	{
		const float propDamage = 175;
		return Setup.Data is WeaponData { DealsClubDamage: true }
			? propDamage * (prop.Model?.GetData<PropDamageModifiers>()?.Club ?? 1)
			: propDamage;
	}

	internal static SourceModelSequenceData[] ActionVariants( Model model, string activity )
	{
		var sequences = ModelSequences.Of( model );
		if ( sequences.Get( FindAction( sequences, activity ) ) is not { } preferred ) return [];
		var clips = model.AnimationClips();
		return sequences.WithActivity( activity ).Where( s => s.Delta == preferred.Delta &&
			s.ActivityModifiers.SequenceEqual( preferred.ActivityModifiers ) && clips.ContainsKey( s.Name ) ).ToArray();
	}

	internal static string FindAction( ModelSequences sequences, string activity ) =>
		sequences.FindActivity( activity ) ?? sequences.FindGesture( activity );

	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<L4d.SurvivorShove>().Swing();
}
