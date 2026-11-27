using Empire.Core.Contracts;

namespace Empire.Core;

/// <summary>Builds the per-player view of a game. This is the single place secrecy is enforced.</summary>
public static class Projection
{
    public static bool IsNameListVisible(GameState s) =>
        s.Phase == Phase.Revealing || (s.Phase == Phase.Guessing && s.Settings.RevealMode == RevealMode.AlwaysVisible);

    public static PlayerView For(GameState s, Guid viewerId, DateTimeOffset now)
    {
        var round = s.Round;
        var inRound = s.Phase != Phase.Lobby && round is not null;
        var roundOver = s.Phase == Phase.RoundOver;
        var guessing = s.Phase is Phase.Guessing or Phase.RoundOver;

        var players = s.Players.OrderBy(p => p.Seat).Select(p =>
        {
            var participating = inRound && round!.Participants.Contains(p.Id);
            Guid? emperor = participating && guessing && round!.EmperorOf.TryGetValue(p.Id, out var e) ? e : null;
            var absorbed = emperor is { } em && em != p.Id;
            var revealed = participating && (roundOver || absorbed) ? round!.Submissions.GetValueOrDefault(p.Id) : null;

            return new PlayerDto(
                p.Id,
                p.DisplayName,
                p.Seat,
                p.IsConnected,
                p.HasLeft,
                s.HostId == p.Id,
                p.Score,
                participating,
                HasSubmitted: participating && s.Phase == Phase.Submitting && round!.Submissions.ContainsKey(p.Id),
                emperor,
                EmpireSize: emperor == p.Id ? round!.EmpireSize(p.Id) : 0,
                revealed);
        }).ToList();

        var view = new PlayerView
        {
            RoomCode = s.RoomCode,
            Phase = s.Phase,
            YouId = viewerId,
            HostId = s.HostId,
            Settings = s.Settings,
            Players = players,
            ServerTime = now,
            PhaseDeadline = s.PhaseDeadline,
            RoundNumber = round?.Number ?? 0,
        };
        if (!inRound) return view;

        var r = round!;
        var logVisible = s.Settings.GuessLogVisible || roundOver;
        var myEmpire = r.EmperorOf.TryGetValue(viewerId, out var me) ? me : (Guid?)null;

        return view with
        {
            YourName = r.Submissions.GetValueOrDefault(viewerId),
            YourNameWasAutoAssigned = r.AutoAssigned.Contains(viewerId),
            SubmittedCount = s.Phase == Phase.Submitting ? r.Submissions.Count : r.Participants.Length,
            ParticipantCount = r.Participants.Length,
            NameList = IsNameListVisible(s) ? r.NameList : null,
            CurrentTurnId = r.CurrentTurn,
            TurnDeadline = r.TurnDeadline,
            Log = logVisible ? [.. r.Log.Select(g => new GuessDto(g.Sequence, g.GuesserId, g.TargetId, g.Guess, g.Correct, g.At))] : [],
            Chat = myEmpire is { } empire && s.Phase == Phase.Guessing
                ? [.. r.Chat.Where(m => m.EmpireId == empire).Select(m => new ChatDto(m.SenderId, m.Text, m.At))]
                : [],
            Result = roundOver ? BuildResult(s, r) : null,
        };
    }

    private static RoundResultDto BuildResult(GameState s, Round r)
    {
        var entries = r.Participants
            .Select(id => new RevealEntryDto(r.Submissions[id], id, s.FindPlayer(id)?.DisplayName, false, r.AutoAssigned.Contains(id)))
            .Concat(r.Decoys.Select(d => new RevealEntryDto(d, null, null, true, false)))
            .ToList();
        return new RoundResultDto(r.Number, entries, r.Winners, r.EndReason ?? RoundEndReason.LastEmperorStanding);
    }
}
