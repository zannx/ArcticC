// ArcticC Frost Relay sound v1
// Consume game.effect records only when a new frame arrives, never on repaint.
function gameAudio(button, labels) {
    let audio;
    let enabled = false;
    function display() {
        button.setAttribute('aria-pressed',String(enabled));
        button.textContent = labels[Number(enabled)];
    }
    button.onclick = async () => {
        if (enabled) {
            enabled = false;
            display();
            return;
        }
        try {
            audio ??= new AudioContext();
            await audio.resume();
            enabled = true;
        } catch {
            button.disabled = true;
        }
        display();
    };
    display();
    return effects => {
        if (!enabled || audio.state !== 'running') return;
        for (const [from,to,ms,volume] of effects.slice(0,4)) {
            if (![from,to,ms,volume].every(Number.isFinite) || from < 20 || to < 20 ||
                from > 12000 || to > 12000 || ms < 10 || ms > 500 || volume <= 0 || volume > .2) continue;
            const source = audio.createOscillator(), gain = audio.createGain();
            const now = audio.currentTime, end = now + ms/1000;
            source.frequency.setValueAtTime(from,now);
            source.frequency.exponentialRampToValueAtTime(to,end);
            gain.gain.setValueAtTime(0,now);
            gain.gain.linearRampToValueAtTime(volume,now+.004);
            gain.gain.exponentialRampToValueAtTime(.0001,end);
            source.connect(gain).connect(audio.destination);
            source.start(now);
            source.stop(end);
        }
    };
}
