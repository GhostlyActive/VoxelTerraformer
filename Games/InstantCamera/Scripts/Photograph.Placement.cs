using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.World;

namespace Games.InstantCamera;

internal sealed partial class Photograph
{
    /// <summary>
    /// A photograph put down: the turn it gave its pieces, the pieces themselves, now standing
    /// in the world, and the bodies that were in its way and lost something to it. It holds on
    /// to the <see cref="Hole"/> it cut for them and to where its pieces came from, so that it
    /// can be taken back: then the place is, block for block, what it was.
    /// </summary>
    public sealed class Placement
    {
        private readonly IBodyHost? _host;
        private readonly Hole? _hole;
        private readonly List<(Vector3 Position, Quaternion Orientation, float Spin)> _homes = new();
        private bool _takenBack;

        public Quaternion Rotation { get; }
        public IReadOnlyList<VoxelBody> Pieces { get; }
        public IReadOnlyList<VoxelBody> Cut { get; }

        /// <summary>Pieces stood somewhere by hand, with nothing cut away for them: there is nothing to take back</summary>
        public Placement(Quaternion rotation, IReadOnlyList<VoxelBody> pieces, IReadOnlyList<VoxelBody> cut)
        {
            Rotation = rotation;
            Pieces = pieces;
            Cut = cut;
        }

        private Placement(IBodyHost host, Quaternion rotation, IReadOnlyList<VoxelBody> pieces, Hole hole)
            : this(rotation, pieces, hole.Cut)
        {
            _host = host;
            _hole = hole;
        }

        /// <summary>Bytes held on to for taking the photograph back</summary>
        public long KeptBytes => _hole?.KeptBytes ?? 0;

        /// <summary>The hole that was cut for the pieces, if they were put down by a photograph</summary>
        public Hole? Hole => _hole;

        /// <summary>
        /// Puts pieces down that were seen from <paramref name="from"/>, as seen from
        /// <paramref name="to"/>: whatever stands inside the frame there is cut away, out of the
        /// world and out of every body but <paramref name="spared"/>, and the pieces take its
        /// place exactly as they were seen.
        /// </summary>
        public static Placement Put(IBodyHost host, IReadOnlyList<VoxelBody> pieces, CameraPose from, CameraPose to,
            float tanHalf, float near, float depth, float preciseReach, VoxelBody? spared = null)
        {
            FrustumVolume volume = FrustumVolume.FromPose(to, tanHalf, tanHalf, near, depth);
            (Quaternion rotation, Vector3 translation) = CameraPose.Between(from, to);

            var placement = new Placement(host, rotation, pieces, Hole.Carve(host, volume, preciseReach, spared));

            // The meshes are in each piece's own frame, so moving a piece leaves them valid
            foreach (VoxelBody piece in pieces)
            {
                placement._homes.Add((piece.Position, piece.Orientation, piece.Spin));

                piece.Position = Vector3.Transform(piece.Position, rotation) + translation;
                piece.Orientation = Quaternion.Normalize(rotation * piece.Orientation);
                host.AddBody(piece);
            }

            return placement;
        }

        /// <summary>
        /// Takes the photograph back out of the world. Its pieces leave and are again where they
        /// were photographed, wherever they have got to, and the hole that was cut for them is
        /// filled with what it took.
        /// </summary>
        public void TakeBack()
        {
            if (_host == null || _hole == null) throw new InvalidOperationException("Pieces stood by hand cut nothing away: there is nothing to take back");
            if (_takenBack) throw new InvalidOperationException("This photograph was taken back already");
            _takenBack = true;

            for (int i = 0; i < Pieces.Count; i++)
            {
                VoxelBody piece = Pieces[i];

                // A piece somebody took out for good lost its meshes with that
                if (_host.Bodies.Contains(piece)) _host.WithdrawBody(piece);
                else piece.MarkAllDirty();

                (piece.Position, piece.Orientation, piece.Spin) = _homes[i];
            }

            _hole.Fill();
        }
    }
}
