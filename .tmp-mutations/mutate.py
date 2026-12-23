import sys
W='src/AutoEqualizer/SoundDna/SoundDnaWindow.xaml.cs'; P='src/AutoEqualizer/SoundDna/PreviewThrottle.cs'
M={
'vote-gate-ui':[(W,'VoteA.IsEnabled = VoteNone.IsEnabled = VoteB.IsEnabled = _heardA && _heardB;','VoteA.IsEnabled = VoteNone.IsEnabled = VoteB.IsEnabled = _heardA || _heardB;')],
'double-vote':[(W,'|| !_heardA || !_heardB) return;',') return;')],
'failed-audition-counts':[(W,'        var name = isA ? "A" : "B";\n','        var name = isA ? "A" : "B";\n        if (isA) _heardA = true; else _heardB = true;\n')],
'votes-swapped':[(W,'OnVoteA(object sender, RoutedEventArgs e) => Vote(PreferenceVote.A)','OnVoteA(object sender, RoutedEventArgs e) => Vote(PreferenceVote.B)'),(W,'OnVoteB(object sender, RoutedEventArgs e) => Vote(PreferenceVote.B)','OnVoteB(object sender, RoutedEventArgs e) => Vote(PreferenceVote.A)')],
'save-without-preview':[(W,'if (_readyToSave != intensity)\n            {\n                ShowSaveError','if (false)\n            {\n                ShowSaveError')],
'save-skips-waiting-value':[(W,'if (_readyToSave != intensity)\n        {\n            // Only','if (_readyToSave is null)\n        {\n            // Only')],
'preview-clears-save-error':[(W,'        _playError = message;\n','        _playError = message; if (message is null) _saveError = null;\n')],
'no-cancel-on-close':[(W,'        _closed = true;\n        _preview.Cancel();\n','')],
'result-after-close-used':[(W,'return _closed ? null : succeeded;','return succeeded;')],
'reentrant-calls':[(W,'if (_calling || _closed) return null;','if (_closed) return null;'),(W,'|| _calling) return;',') return;'),(W,'if (_calling || _session','if (_session'),(W,'if (_calling) return;','')],
'busy-value-lost':[(W,'            _preview.RunLater(); //','            //')],
'no-throttle':[(P,'if (_sinceLast.IsRunning && _sinceLast.Elapsed < Interval) RunLater();\n        else RunNow();','RunNow();')],
'no-trailing':[(P,'if (_sinceLast.IsRunning && _sinceLast.Elapsed < Interval) RunLater();\n        else RunNow();','if (!_sinceLast.IsRunning || _sinceLast.Elapsed >= Interval) RunNow();')],
'enter-repeat':[(W,'if (e is { Key: Key.Enter, IsRepeat: true }) e.Handled = true;','')],
'esc-ignored':[(W,'if (e.Handled || e.Key != Key.Escape) return;','return;')],
}
if len(sys.argv)<2: print(' '.join(M)); sys.exit()
for f,a,b in M[sys.argv[1]]:
    s=open(f,encoding='utf-8-sig',newline='').read().replace('\r\n','\n'); assert s.count(a)>=1,(f,a); open(f,'w',encoding='utf-8').write(s.replace(a,b))
