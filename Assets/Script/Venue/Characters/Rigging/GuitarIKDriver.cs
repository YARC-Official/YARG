using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Venue.Instruments;
using AnimationStateType = YARG.Venue.Characters.VenueCharacter.AnimationStateType;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Procedural Guitar &amp; Bass IK driver. Evaluates 2-point fret interpolation for the left hand
    /// and a strum impulse arc for the right hand in instrument-local space.
    /// <para>
    /// Pure per-frame driving: the instrument is already mounted, scaled and bound by
    /// <c>CharacterAssembler</c> before this driver is ever ticked.
    /// </para>
    /// </summary>
    public class GuitarIKDriver : InstrumentIKDriverBase
    {
        private const float DEFAULT_FRET           = 5f;
        private const float FRET_SMOOTH_TIME       = 0.045f;
        private const float DEFAULT_STRUM_DURATION = 0.10f;
        private const float STRUM_SMOOTH_TIME      = 0.025f;
        private const float STRUM_WRIST_PITCH_DEG  = 15f;
        private const float WEIGHT_BLEND_SPEED     = 6f;

        private GuitarInstrumentAnchors _guitarAnchors;

        private float _targetFret   = DEFAULT_FRET;
        private float _smoothedFret = DEFAULT_FRET;
        private float _fretVel;
        private bool  _hasChartedHandPositions;
        private bool  _isSolo;

        private float _leftWeight = 1f;
        private float _rightWeight;

        private float _strumTimer    = DEFAULT_STRUM_DURATION;
        private float _strumDuration = DEFAULT_STRUM_DURATION;
        private float _strumDir      = 1f;
        private float _strumArc;
        private float _strumArcVel;

        public override void Initialize(VenueCharacter character, CharacterRigController rig, InstrumentAnchors anchors)
        {
            base.Initialize(character, rig, anchors);

            _guitarAnchors = anchors as GuitarInstrumentAnchors;
            if (_guitarAnchors == null)
            {
                YargLogger.LogWarning("GuitarIKDriver requires GuitarInstrumentAnchors; IK will remain inactive.");
                return;
            }

            if (rig == null)
            {
                YargLogger.LogWarning("GuitarIKDriver requires CharacterRigController; IK will remain inactive.");
                return;
            }

            Reset();
        }

        public override void OnLeftHandPositionChanged(int fretIndex1To20)
        {
            _hasChartedHandPositions = true;
            _targetFret = Mathf.Clamp(fretIndex1To20, 1, 20);
        }

        public override void OnGuitarNote(GuitarNote note, bool isStrumUp)
        {
            if (!_hasChartedHandPositions && note != null)
            {
                int lowestFret = int.MaxValue;
                foreach (var child in note.AllNotes)
                {
                    if (child.Fret > 0 && child.Fret < (int) FiveFretGuitarFret.Open && child.Fret < lowestFret)
                    {
                        lowestFret = child.Fret;
                    }
                }

                if (lowestFret < int.MaxValue)
                {
                    int zeroBased = Mathf.Clamp(lowestFret - 1, 0, 5);
                    int mapped = 1 + zeroBased * 2;
                    if (_isSolo)
                    {
                        mapped = Mathf.Min(20, mapped + 5);
                    }

                    _targetFret = mapped;
                }
            }

            _strumTimer = 0f;
            _strumDuration = DEFAULT_STRUM_DURATION;
            _strumDir = isStrumUp ? -1f : 1f;
        }

        public override void OnGenericStateChanged(AnimationStateType state)
        {
            _isSolo = state == AnimationStateType.PlayingSolo;
        }

        public override void Tick(float deltaTime, double songTime)
        {
            if (_guitarAnchors == null || Rig == null || deltaTime <= 0f)
            {
                return;
            }

            // Constant for now: there is no useful right-hand animation to blend against when not playing.
            // TODO: If an idle anim for the right hand ever exists, make this follow the playing/idle state instead.
            const float targetRightWeight = 1f;

            _rightWeight = Mathf.MoveTowards(_rightWeight, targetRightWeight, deltaTime * WEIGHT_BLEND_SPEED);
            // Constant until the left hand gets an idle animation to blend against, so the weight is never moved
            // _leftWeight = 1f;

            _smoothedFret = Mathf.SmoothDamp(
                _smoothedFret,
                _targetFret,
                ref _fretVel,
                FRET_SMOOTH_TIME,
                Mathf.Infinity,
                deltaTime);

            var spaceRoot = _guitarAnchors.transform;
            _guitarAnchors.EvaluateFretLocal(_smoothedFret, spaceRoot, out var lhLocalPos, out var lhLocalRot);
            lhLocalPos -= ComputePalmCorrection(Rig.LeftHandCalibration, lhLocalRot);
            Rig.SetLeftHandLocalTarget(lhLocalPos, lhLocalRot, _leftWeight, _leftWeight);

            if (_guitarAnchors.LeftElbowHint != null)
            {
                var leftHintLocal = spaceRoot.InverseTransformPoint(_guitarAnchors.LeftElbowHint.position);
                Rig.SetLeftElbowLocalHint(leftHintLocal, _leftWeight);
            }

            if (_guitarAnchors.StrumTarget != null)
            {
                _strumTimer = Mathf.Min(_strumTimer + deltaTime, _strumDuration);

                var strumTransform = _guitarAnchors.StrumTarget;
                var baseLocalPos = spaceRoot.InverseTransformPoint(strumTransform.position);
                var baseLocalRot = Quaternion.Inverse(spaceRoot.rotation) * strumTransform.rotation;
                baseLocalPos -= ComputePalmCorrection(Rig.RightHandCalibration, baseLocalRot);

                float progress = _strumDuration > 0f ? Mathf.Clamp01(_strumTimer / _strumDuration) : 1f;
                float targetArc = Mathf.Sin(progress * Mathf.PI) * _strumDir;
                _strumArc = Mathf.SmoothDamp(
                    _strumArc,
                    targetArc,
                    ref _strumArcVel,
                    STRUM_SMOOTH_TIME,
                    Mathf.Infinity,
                    deltaTime);
                var localRight = baseLocalRot * Vector3.right;
                var rhLocalPos = baseLocalPos + localRight * (_strumArc * _guitarAnchors.StrumArcAmplitude);
                var rhLocalRot = baseLocalRot * Quaternion.Euler(_strumArc * STRUM_WRIST_PITCH_DEG, 0f, 0f);
                Rig.SetRightHandLocalTarget(rhLocalPos, rhLocalRot, _rightWeight, _rightWeight);
            }

            if (_guitarAnchors.RightElbowHint != null)
            {
                var rightHintLocal = spaceRoot.InverseTransformPoint(_guitarAnchors.RightElbowHint.position);
                Rig.SetRightElbowLocalHint(rightHintLocal, _rightWeight);
            }
        }

        /// <summary>
        /// Anchor lines pin the hand <em>bone</em> (the wrist), and they are authored for one avatar's palm length, so
        /// the wrist has to be moved back until the <em>knuckle line</em>, not the wrist, lands where the authoring
        /// avatar's does. Shared with the reach rule (see <see cref="InstrumentReachSolver.ComputeWristTarget"/>) so the
        /// point that gets measured is the point this drives the hand to.
        /// </summary>
        private Vector3 ComputePalmCorrection(in HandCalibration calibration, Quaternion canonicalLocalRot)
        {
            if (_guitarAnchors == null)
            {
                return Vector3.zero;
            }

            return InstrumentReachSolver.ComputePalmCorrection(
                calibration,
                canonicalLocalRot,
                _guitarAnchors.EffectiveReferencePalmLength);
        }

        public override void Reset()
        {
            _targetFret = DEFAULT_FRET;
            _smoothedFret = DEFAULT_FRET;
            _fretVel = 0f;
            _hasChartedHandPositions = false;
            _isSolo = false;
            _leftWeight = 1f;
            _rightWeight = 0f;
            _strumTimer = _strumDuration;
            _strumDir = 1f;
            _strumArc = 0f;
            _strumArcVel = 0f;
        }
    }
}
