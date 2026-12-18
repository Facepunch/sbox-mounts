using System;

namespace Source1.Hl2;

sealed class PhysCannonEffects : IDisposable
{
	static readonly string[] WorldProngs = ["fork1m", "fork1t", "fork2m", "fork2t", "fork3m", "fork3t"];
	static readonly string[] ViewProngs = ["fork1b", "fork1m", "fork1t", "fork2b", "fork2m", "fork2t"];
	static readonly string[] ViewTips = ["fork1t", "fork2t"];
	static readonly string[] WorldTips = ["fork1t", "fork2t", "fork3t"];
	static readonly Curve PuntWidth = BeamWidth( 6.4f, 12.8f );
	static readonly Curve WorldBeamWidth = BeamWidth( 0.5f, 2 );
	static Curve BeamWidth( float start, float end ) => new( new Curve.Frame( 0, start ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, end ) );
	// StartEffects tints the prong glows kRenderTransAdd 255, 128, 0.
	static readonly Color GlowColor = new( 1, 0.5f, 0 );
	SkinnedModelRenderer _renderer;
	SourceViewModel _view;
	GameObject _root;
	GameObject _coreAnchor;
	LineRenderer _puntBeam;
	Vector3 _impact;
	SpriteRenderer _core;
	SpriteRenderer _blast;
	readonly List<SpriteRenderer> _glows = new();
	readonly List<SpriteRenderer> _endcaps = new();
	readonly List<(GameObject Tip, LineRenderer Beam, float Width, float Noise)> _beams = new();
	readonly float[] _beamNoise = new float[129];
	readonly Dictionary<SpriteRenderer, GameObject> _anchors = new();
	TimeSince _launch = 10;
	TimeUntil _changeAt;
	bool _closePending;
	bool _open;
	float _elementFrom;
	TimeSince _elementMoved = 10;
	SoundHandle _holdSound;
	Vector2 _coreFrom, _coreTarget, _coreValue;
	TimeSince _coreChanged;
	bool _motorHolding;
	TimeSince _motorChanged;
	float _releaseVolume;

	public void Launch( GravityWeapon weapon, bool fromHold, Vector3 impact )
	{
		_impact = impact;
		_launch = 0;
		_changeAt = fromHold ? 0.1f : 0.5f;
		_closePending = true;
		var direction = (impact - weapon.AimRay.Position).Normal;
		WeaponEffects.GaussImpact( impact - direction * 4, Particles.InCube( 1 ), MountContent.OfWeapon( weapon ) );
	}

	public void Update( GravityWeapon weapon, GameObject held, bool ready )
	{
		var model = weapon.WeaponModel;
		var renderer = model.IsValid() ? model.Renderer : null;
		if ( renderer != _renderer )
		{
			Dispose();
			_renderer = renderer;
		}
		if ( !renderer.IsValid() || !renderer.Model.IsValid() || !renderer.Enabled ) return;
		var mount = MountContent.Of( renderer.Model );
		if ( !_root.IsValid() ) Build( renderer, model as SourceViewModel, mount );
		var holding = held.IsValid();
		UpdateElements( weapon, holding, ready );
		UpdateMotor( weapon, holding, mount );
		var energized = holding || weapon.Pulling;
		var equipped = weapon.IsHeld && weapon.Active;
		UpdateCore( energized, equipped );
		float launchAge = _launch;
		if ( launchAge < 0.1f )
			MountedEffects.SetSprite( _blast, float.Lerp( 0.1f, 2, launchAge * 10 ), 255 * (1 - launchAge * 10) );
		else
			MountedEffects.SetSprite( _blast, 0.1f, equipped && !energized ? 255 : 0 );
		foreach ( var glow in _glows )
			MountedEffects.SetSprite( glow, Game.Random.Float( 0.3f, 0.35f ), Game.Random.Float( 16, 24 ), GlowColor );
		foreach ( var endcap in _endcaps )
			MountedEffects.SetSprite( endcap, Game.Random.Float( 0.1f, 0.15f ), energized ? Game.Random.Float( 200, 255 ) : 0 );
		foreach ( var arc in _beams )
			arc.Beam.Enabled = arc.Tip.IsValid() && energized;
		if ( _puntBeam.IsValid() ) _puntBeam.Enabled = launchAge < 0.1f;
		if ( !_view.IsValid() ) Follow();
	}

	/// <summary>
	/// Moves the effects onto the attachments. The weapon also calls this once the viewmodel is placed for the frame,
	/// which happens after updates, so they don't trail the view.
	/// </summary>
	public void Follow()
	{
		foreach ( var (sprite, anchor) in _anchors )
		{
			if ( !sprite.IsValid() || !anchor.IsValid() ) continue;
			sprite.WorldPosition = Place( anchor );
		}
		foreach ( var (tip, beam, width, noise) in _beams )
		{
			if ( !tip.IsValid() || !beam.IsValid() || !beam.Enabled ) continue;
			DrawBeam( beam, Place( tip ), Place( _coreAnchor ), width, noise );
		}
		if ( _puntBeam.IsValid() && _puntBeam.Enabled )
			DrawBeam( _puntBeam, _impact, Place( _coreAnchor ), 12.8f, 2 );
	}

	/// <summary>
	/// OpenElements and CloseElements: the claws spline between closed and open over 0.2s
	/// through the viewmodel's "active" pose parameter.
	/// </summary>
	void UpdateElements( GravityWeapon weapon, bool holding, bool ready )
	{
		var open = _open;
		if ( holding || (ready && _launch >= 0.25f) )
		{
			_closePending = false;
			open = true;
		}
		else if ( _changeAt <= 0 )
		{
			if ( _closePending ) open = false;
			else _changeAt = 0.5f;
			_closePending = !_closePending;
		}

		if ( open != _open )
		{
			_elementFrom = Element();
			_elementMoved = 0;
			_open = open;
			_view?.OnClawsChanged( holding );
			if ( !weapon.IsProxy && weapon.IsHeld ) weapon.PlayClawSound( open );
		}
		_view?.SetPoseParameter( "active", Element() );
	}

	void UpdateCore( bool holding, bool equipped )
	{
		if ( !_core.IsValid() ) return;
		var target = holding ? new Vector2( 0.2f, 255 ) : equipped ? new Vector2( 0.15f, 128 ) : Vector2.Zero;
		if ( target != _coreTarget )
		{
			_coreFrom = _coreValue;
			_coreTarget = target;
			_coreChanged = 0;
		}
		_coreValue = new Vector2(
			float.Lerp( _coreFrom.x, target.x, Math.Min( 1, _coreChanged * 5 ) ),
			float.Lerp( _coreFrom.y, target.y, Math.Min( 1, _coreChanged / (holding ? 0.1f : 0.2f) ) ) );
		MountedEffects.SetSprite( _core, _coreValue.x, _coreValue.y );
	}

	void UpdateMotor( GravityWeapon weapon, bool holding, string mount )
	{
		if ( holding != _motorHolding )
		{
			_motorHolding = holding;
			_motorChanged = 0;
			if ( holding && _holdSound is null && Sounds.Sound( "Weapon_PhysCannon.HoldSound", mount ) is { } sound )
				_holdSound = weapon.GameObject.PlaySound( sound );
			else if ( !holding ) _releaseVolume = _holdSound?.Volume ?? 0;
		}
		if ( _holdSound is null ) return;
		var volume = holding ? 0.8f * Math.Min( 1, _motorChanged * 2 ) : _releaseVolume * Math.Max( 0, 1 - _motorChanged );
		_holdSound.Volume = volume;
		_holdSound.Pitch = float.Lerp( 0.5f, 1, volume / 0.8f );
		if ( !holding && volume == 0 )
		{
			_holdSound.Stop();
			_holdSound = null;
		}
	}

	void DrawBeam( LineRenderer beam, Vector3 start, Vector3 end, float maxWidth, float noise )
	{
		var delta = end - start;
		var length = delta.Length;
		var side = (beam.Scene.Camera?.WorldRotation.Forward ?? Vector3.Forward).Cross( delta ).Normal;
		var count = (int)(length * 0.25f) + 3;
		var overlapLimit = (int)(length / (maxWidth * 0.707f)) + 1;
		count = Math.Clamp( Math.Min( count, overlapLimit ), 2, 128 );
		var points = beam.VectorPoints;
		if ( points.Count > count ) points.RemoveRange( count, points.Count - count );
		while ( points.Count < count ) points.Add( default );

		// Source samples a midpoint-displacement waveform perpendicular to the beam and camera.
		for ( var half = 64; half > 0; half /= 2 )
		{
			for ( var i = half; i < 128; i += half * 2 )
				_beamNoise[i] = (_beamNoise[i - half] + _beamNoise[i + half]) * 0.5f + Random.Shared.Float( -1, 1 ) * (half / 64f);
		}
		// The first and last noise samples stay zero, pinning both ends to their attachments.
		var last = count - 1;
		for ( var i = 0; i < count; i++ )
			points[i] = start + delta * (i / (float)last) + side * (_beamNoise[i * 128 / last] * length * 0.01f * noise);

		beam.Texturing = beam.Texturing with { Scale = length * 0.01f };
	}

	float Element()
	{
		var t = Math.Clamp( _elementMoved / (_open ? 0.2f : 0.5f), 0, 1 );
		var spline = t * t * (3 - 2 * t);
		return float.Lerp( _elementFrom, _open ? 1 : 0, spline );
	}

	Vector3 Place( GameObject anchor ) => _view.IsValid() ? _view.DrawnPosition( anchor ) : anchor.WorldPosition;

	SpriteRenderer AddSprite( GameObject anchor, string name, string mount )
	{
		var sprite = MountedEffects.AddSprite( _root, name, mount );
		if ( !sprite.IsValid() ) return null;
		sprite.RenderOptions.Game = !_view.IsValid();
		sprite.RenderOptions.Overlay = _view.IsValid();
		_anchors[sprite] = anchor;
		return sprite;
	}

	void Build( SkinnedModelRenderer renderer, SourceViewModel view, string mount )
	{
		_view = view;
		var viewModel = view.IsValid();
		_root = new GameObject( true, "Physcannon effects" );
		_root.NetworkMode = NetworkMode.Never;
		var coreName = renderer.Model.Attachments.All.FirstOrDefault()?.Name;
		var core = coreName is null ? renderer.GameObject : renderer.GetAttachmentObject( coreName ) ?? renderer.GameObject;
		_coreAnchor = core;
		_core = AddSprite( core, "sprites/orangecore1", mount );
		_blast = AddSprite( core, "sprites/orangecore2", mount );
		const string beamMaterial = "sprites/orangelight1";
		_puntBeam = MountedEffects.AddBeam( _root, beamMaterial, mount );
		if ( _puntBeam.IsValid() )
		{
			_puntBeam.Width = PuntWidth;
			_puntBeam.Color = Color.White;
			_puntBeam.Enabled = false;
		}
		foreach ( var name in viewModel ? ViewProngs : WorldProngs )
		{
			var prong = renderer.GetAttachmentObject( name );
			if ( prong.IsValid() && AddSprite( prong, "sprites/glow04_noz", mount ) is { } glow ) _glows.Add( glow );
		}

		Material viewBeam = null;
		foreach ( var name in viewModel ? ViewTips : WorldTips )
		{
			var tip = renderer.GetAttachmentObject( name );
			if ( !tip.IsValid() ) continue;
			if ( AddSprite( tip, "sprites/orangeflare1", mount ) is { } endcap ) _endcaps.Add( endcap );
			// The viewmodel has two independently flickering arcs on each visible fork.
			for ( int i = 0; i < (viewModel ? 2 : 1); i++ )
			{
				if ( MountedEffects.AddBeam( _root, beamMaterial, mount ) is not { } beam ) continue;
				var width = viewModel ? Game.Random.Float( 2, 4 ) : 2;
				beam.Width = viewModel ? BeamWidth( 0, width ) : WorldBeamWidth;
				beam.Color = (Color.White * (128f / 255)).WithAlpha( 1 );
				beam.RenderOptions.Game = !viewModel;
				beam.RenderOptions.Overlay = viewModel;
				if ( viewModel && beam.Texturing.Material is { IsValid: true } material )
				{
					// The overlay isolates the forks from walls. Its own depth buffer hides arcs behind the gun.
					if ( viewBeam is null )
					{
						viewBeam = material.CreateCopy();
						viewBeam.SetFeature( "F_SOURCE_IGNORE_Z", 0 );
					}
					beam.Texturing = beam.Texturing with { Material = viewBeam };
				}
				beam.Texturing = beam.Texturing with { Scroll = 25 };
				_beams.Add( (tip, beam, width, Game.Random.Float( 8, 16 )) );
			}
		}
	}

	public void Dispose()
	{
		_holdSound?.Stop( 0.2f );
		_holdSound = null;
		_motorHolding = false;
		_coreFrom = _coreTarget = _coreValue = Vector2.Zero;
		_root?.Destroy();
		_root = null;
		_puntBeam = null;
		_view = null;
		_glows.Clear();
		_endcaps.Clear();
		_beams.Clear();
		_anchors.Clear();
	}
}
