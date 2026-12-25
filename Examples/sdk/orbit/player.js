// ArcticC Frost Relay v1
// Drawing and input live here. The CLI owns physics, score and victory.
'use strict';
const byId = id => document.getElementById(id);
const playEffects = gameAudio(byId('sound'), ['Sound off','Sound on']);
const canvas = byId('sky'), ctx = canvas.getContext('2d');
const sky = document.createElement('canvas');
sky.width = canvas.width;
sky.height = canvas.height;
const bg = sky.getContext('2d');
bg.scale(2, 2);
const night = bg.createLinearGradient(0, 0, 0, 380);
night.addColorStop(0, '#0a1535');
night.addColorStop(.58, '#17637d');
night.addColorStop(1, '#ceaaaf');
bg.fillStyle = night;
bg.fillRect(0, 0, 640, 380);
let seed = 814;
function random() { seed = seed * 48271 % 2147483647; return seed / 2147483647; }
for (let i=0; i<270; ++i) {
    bg.fillStyle = 'rgba(248,249,255,' + random() + ')';
    bg.fillRect(random()*640, random()*230, 1, 1);
}
for (const offset of [0,65]) {
    for (let x=0; x<640; x+=2) {
        const y = 124 + offset*.45 + 32*Math.sin((x+offset)*.014) + 10*Math.cos(x*.033);
        const strand = bg.createLinearGradient(x, y-115, x, y);
        strand.addColorStop(0,'#68e5fc00');
        strand.addColorStop(1,'rgba(101,255,194,' + (.09+.15*random()) + ')');
        bg.fillStyle = strand;
        bg.fillRect(x,y-115,2,115);
    }
}
for (let layer=0; layer<4; ++layer) {
    bg.fillStyle = ['#286282','#284970','#142e58','#0c1a34'][layer];
    bg.beginPath();
    bg.moveTo(0,380);
    for (let x=0; x<=660; x+=30) {
        bg.lineTo(x, 227 + 39*layer + 14*Math.cos(x/53+layer) - random()*47);
    }
    bg.lineTo(640,380);
    bg.fill();
}
ctx.scale(2,2);
function polygon(color, points) {
    ctx.fillStyle = color;
    ctx.beginPath();
    for (let i=0; i<points.length; i+=2) ctx.lineTo(points[i],points[i+1]);
    ctx.closePath();
    ctx.fill();
}
function drawSprite([kind,x,y,w,h], clock) {
    ctx.save();
    ctx.translate(x+w/2, y+h/2);
    ctx.scale(w/2,h/2);
    if (kind === 'ship') {
        const trail = 2.1 * (frame?.flame ?? 1);
        polygon('#4ff9d8', [-.18,.5, 0,trail, .18,.5]);
        polygon('#309db2', [-1,.6, 0,-1, 1,.6, 0,.3]);
        polygon('#e3faff', [-1,.55, 0,-1, -.32,.43]);
        polygon('#c4e7fc', [1,.55, 0,-1, .32,.43]);
        polygon('#81f2fa', [-.32,.48, 0,-1, .32,.48, 0,.86]);
        polygon('#17547a', [-.16,.22, 0,-.55, .16,.22]);
    } else if (kind === 'spark') {
        ctx.shadowColor='#69ffcf';
        ctx.shadowBlur=22;
        polygon('#65ffcb', [0,-1,.76,0,0,1,-.76,0]);
        ctx.shadowBlur=0;
        polygon('#efffff', [0,-1,0,.24,-.76,0]);
        polygon('#10aeae', [0,.24,0,1,.76,0]);
    } else {
        ctx.rotate(clock/850+x);
        ctx.shadowColor='#ff6337';
        ctx.shadowBlur=13;
        polygon('#ff995f', [-1,0,-.52,-.87,.36,-1,1,-.24,.74,.72,-.3,1,-.8,.58]);
        ctx.shadowBlur=0;
        polygon('#973b39', [-.81,0,-.3,-.67,.27,-.8,.85,-.12,.62,.56,-.1,.94]);
        polygon('#542941', [-.3,-.67,.1,-.3,.32,.6,-.1,.94,-.81,0]);
        polygon('#ffd386', [.2,-.77,.6,-.43,.27,-.21]);
    }
    ctx.restore();
}

const keys = new Set(), pointers = new Map();
let playing=false, busy=false, reset=true, frame=null, previous=null, received=0, sent=0;
function down(id) {
    return keys.has(id) || Array.from(pointers.values()).includes(id);
}
function stop(title, message, label, restart) {
    playing=false;
    reset=restart;
    keys.clear();
    pointers.clear();
    byId('title').textContent=title;
    byId('message').textContent=message;
    byId('start').textContent=label;
    byId('screen').hidden=false;
    byId('pause').textContent='Play';
}
function toggle() {
    if (playing) return stop('Flight paused', 'Your route is on hold.', 'Resume', false);
    if (busy) return;
    playing=true;
    sent=0;
    byId('screen').hidden=true;
    byId('pause').textContent='Pause';
}
byId('pause').textContent='Play';
byId('start').onclick=byId('pause').onclick=toggle;
for (const id of ['left','right']) {
    const button = byId(id);
    button.onpointerdown = event => {
        button.setPointerCapture(event.pointerId);
        pointers.set(event.pointerId,id);
    };
    button.onlostpointercapture=event => pointers.delete(event.pointerId);
    button.oncontextmenu=event => event.preventDefault();
}
const actions = {ArrowLeft:'left',ArrowRight:'right',KeyA:'left',KeyD:'right'};
addEventListener('keydown', event => {
    if (event.code === 'Space') {
        event.preventDefault();
        if (!event.repeat) toggle();
    } else if (actions[event.code]) {
        event.preventDefault();
        keys.add(actions[event.code]);
    }
});
addEventListener('keyup', event => keys.delete(actions[event.code]));
addEventListener('blur', () => { if (playing) toggle(); });

async function send(now) {
    busy=true;
    const input={ms:sent ? Math.round(now-sent) : 0,left:down('left'),right:down('right'),reset};
    sent=now;
    const controller=new AbortController();
    const timer=setTimeout(() => controller.abort(), 3000);
    try {
        const response=await fetch('/step',{method:'POST',headers:{'Content-Type':'application/json'},
            body:JSON.stringify(input),signal:controller.signal});
        if (!response.ok) throw new Error('HTTP '+response.status);
        const next=await response.json();
        previous=reset ? null : frame;
        frame=next;
        if (playing) playEffects(frame.sounds);
        reset=false;
        received=performance.now();
        byId('score').textContent=String(frame.score).padStart(2,'0')+' / 10';
        byId('fuel').textContent='◆'.repeat(frame.fuel)+'◇'.repeat(3-frame.fuel);
        if (frame.state!=='flying') {
            stop(frame.state==='won' ? 'Relay complete' : 'Shield depleted',
                frame.score+' crystals collected.', 'Fly again', true);
        }
    } catch {
        stop('Signal lost','Restart the local game server, then try again.', 'Reconnect', true);
    } finally { clearTimeout(timer); busy=false; }
}
function draw(now) {
    if (playing && !busy && (sent===0 || now-sent>=30)) send(now);
    for (const id of ['left','right']) byId(id).classList.toggle('active',down(id));
    ctx.drawImage(sky,0,0,640,380);
    if (frame) {
        const fraction=Math.min(1,Math.max(0,(now-received)/30));
        frame.sprites.forEach((sprite,i) => {
            const prior=previous?.sprites[i];
            const current=sprite.slice();
            if (prior && Math.abs(sprite[2]-prior[2])<40) {
                for (const k of [1,2]) current[k]=prior[k]+fraction*(sprite[k]-prior[k]);
            }
            drawSprite(current,now);
        });
        for (const [kind,x,y,w,h] of frame.particles) {
            ctx.fillStyle = kind === 'rock' ? '#ffaa68' : '#67ffdb';
            ctx.fillRect(x,y,w,h);
        }
    } else {
        drawSprite(['ship',296,305,48,23],now);
        drawSprite(['spark',135,133+6*Math.sin(now/600),26,26],now);
        drawSprite(['rock',486,187+5*Math.sin(now/750),36,36],now);
    }
    requestAnimationFrame(draw);
}
requestAnimationFrame(draw);
