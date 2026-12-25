// World coordinates match the 640 x 380 SDK scene. Cache the alpine landscape
// at display resolution so only the active sprites need painting each frame.
function shape(ctx, color, points) {
    ctx.fillStyle = color;
    ctx.beginPath();
    for (let i = 0; i < points.length; i += 2) ctx.lineTo(points[i], points[i+1]);
    ctx.closePath();
    ctx.fill();
}
function landscape(width, height) {
    const sky = document.createElement('canvas');
    sky.width = width;
    sky.height = height;
    const c = sky.getContext('2d');
    c.scale(width/640, height/380);
    let seed = 814;
    function random() { seed = seed * 48271 % 2147483647; return seed / 2147483647; }
    const night = c.createLinearGradient(0,0,0,340);
    for (const [at,color] of [[0,'#080e30'],[.4,'#123367'],[.68,'#24749b'],[.82,'#a790b6'],[1,'#ffb4a1']])
        night.addColorStop(at,color);
    c.fillStyle = night;
    c.fillRect(0,0,640,380);
    for (let i = 0; i < 720; i++) {
        const radius = .14 + random() ** 5 * .77;
        c.fillStyle = 'rgba(230,250,255,' + (.28 + random() * .72) + ')';
        c.beginPath();
        c.arc(random()*640, random()*260, radius, 0, Math.PI*2);
        c.fill();
    }
    c.globalCompositeOperation = 'screen';
    for (const layer of [0,1]) {
        for (let x = 0; x < 640; x += .5) {
            const z = x + layer*75;
            const y = 105 + 39*layer + 41*Math.sin(z*.012) + 10*Math.sin(z*.028) + 5*Math.cos(z*.047);
            const h = 98 + 62 * Math.cos(z*.011) + 25*random();
            const g = c.createLinearGradient(x,y-h,x,y+11);
            g.addColorStop(0,'#4660f300');
            g.addColorStop(.52,layer ? '#8755e263' : '#1ed6db66');
            g.addColorStop(.88,layer ? '#538affb0' : '#10ffd9bb');
            g.addColorStop(.94,layer ? '#a981ff75' : '#77ffd390');
            g.addColorStop(1,'#30fbe400');
            c.globalAlpha = (.52+.48*random()) * (.71 + .26*Math.cos(z*.023)) * (layer ? .78 : 1);
            c.fillStyle = g;
            c.fillRect(x,y-h,.5,h+11);
        }
    }
    c.globalAlpha = 1;
    c.globalCompositeOperation = 'source-over';
    for (let i = 0; i < 14; ++i) {
        const x = i * 51, y = 235 + 45 * random();
        shape(c,'#38618a',[x-81,322, x-17,y+14, x,y, x+91,322]);
        shape(c,'#7494b3',[x-35,y+33, x-17,y+14, x,y, x+12,y+15, x+1,y+10, x-9,y+27, x-13,y+19]);
    }
    // Sunlit snow and shadow facets on each ridge.
    for (const [x,y,s] of [[202,236,.68],[476,217,.88],[603,154,1.31],[78,182,1.08],[1,224,1],[545,251,.79],[138,245,.87]]) {
        c.save();
        c.translate(x,y);
        c.scale(x > 320 ? -s : s,s);
        const rock = c.createLinearGradient(0,0,0,112);
        rock.addColorStop(0,'#42679e');
        rock.addColorStop(1,'#1b385f');
        shape(c,rock,[-107,140,-52,60,-31,47,0,0,22,25,30,27,64,69,75,72,158,140]);
        shape(c,'#182c55',[-112,140,-60,66,-31,47,0,0,8,33,-7,42,-5,61,-35,96,-18,116,-8,140]);
        shape(c,'#8ebcd6',[0,0,22,25,30,27,64,69,32,49,20,36,23,47,10,27,5,37]);
        shape(c,'#c4e6ed',[0,0,22,25,30,27,46,48,30,35,27,37,8,13,16,30,4,19]);
        shape(c,'#507aa7',[-31,47,0,0,-13,36,-13,22]);
        shape(c,'#102649',[-60,116,-14,61,-28,98,-16,112]);
        c.restore();
    }
    for (let layer = 0; layer < 3; layer++) {
        const color = ['#142e53','#0c1d3d','#07152f'][layer];
        for (let x = 0; x < 648; x += 2) {
            const y = 296 + layer*39 + 14*Math.cos(x*.023 + layer*3) - 46*((x-320)/320)**2;
            const h = 4 + random() * (9 + 13*layer);
            c.fillStyle = color;
            c.fillRect(x,y,3,380-y);
            shape(c,color,[x-h*.23,y+2, x-h*.09,y-h*.37, x-h*.16,y-h*.37, x,y-h,
                x+h*.16,y-h*.37, x+h*.09,y-h*.37, x+h*.24,y+2]);
        }
    }
    return sky;
}

function sprite(c, kind, x, y, w, h, clock, flame) {
    c.save();
    c.translate(x+w/2, y+h/2);
    c.scale(w/2,h/2);
    const polygon = (color,points) => shape(c,color,points);
    if (kind === 'ship') {
        c.shadowColor = '#30dffd';
        c.shadowBlur = 18;
        polygon('#19b6ec',[-.19,.55,0,2.6*flame,.19,.55]);
        polygon('#b5fff8',[-.1,.55,0,1.63,.1,.55]);
        c.shadowBlur = 0;
        polygon('#3485b5',[-1,.81,0,-1,1,.81,0,.49]);
        polygon('#daf9ff',[-1,.68,0,-1,-.28,.32]);
        polygon('#8ddafb',[1,.68,0,-1,.28,.32]);
        polygon('#61f7ec',[-.32,.48,0,-1,.32,.48,0,.84]);
        polygon('#123361',[-.17,.23,0,-.55,.17,.23]);
        polygon('#e8ffff',[-.23,.54,.23,.54,.15,.73,-.15,.73]);
    } else if (kind === 'spark') {
        c.shadowColor = '#41ffda';
        c.shadowBlur = 22;
        polygon('#5bffce',[0,-1,.76,0,0,1,-.76,0]);
        c.shadowBlur = 0;
        polygon('#efffff',[0,-1,0,.24,-.76,0]);
        polygon('#0c9ea8',[0,.24,0,1,.76,0]);
        polygon('#adffef',[0,-1,.76,0,0,.24,.56,-.03]);
    } else {
        c.rotate(clock/850+x);
        c.shadowColor = '#ff6337';
        c.shadowBlur = 17;
        polygon('#ff995f',[-1,0,-.52,-.87,.36,-1,1,-.24,.74,.72,-.3,1,-.8,.58]);
        c.shadowBlur = 0;
        polygon('#973b39',[-.81,0,-.3,-.67,.27,-.8,.85,-.12,.62,.56,-.1,.94]);
        polygon('#542941',[-.3,-.67,.1,-.3,.32,.6,-.1,.94,-.81,0]);
        polygon('#ffd386',[.2,-.77,.6,-.43,.27,-.21]);
    }
    c.restore();
}

export function createScene(canvas) {
    const c = canvas.getContext('2d', {alpha:false});
    const sky = landscape(canvas.width,canvas.height);
    c.scale(canvas.width/640,canvas.height/380);
    const intro = [['ship',296,318,48,23],['spark',101,88,23,23],['spark',513,197,23,23],
        ['rock',508,48,34,34],['rock',79,234,34,34]];
    return (clock,frame,previous,mix,effect) => {
        c.drawImage(sky,0,0,640,380);
        const items = frame ? frame.sprites : intro;
        items.forEach(([kind,x,y,w,h],i) => {
            if (y+h < 0) return;
            if (!frame) y += Math.sin(clock/600+i*2)*4;
            else if (previous && mix < 1) {
                const [,px,py] = previous.sprites[i];
                if (y >= py) {
                    x = px + (x-px)*mix;
                    y = py + (y-py)*mix;
                }
            }
            sprite(c,kind,x,y,w,h,clock,frame?.flame ?? .94+.06*Math.sin(clock/45));
        });
        for (const [kind,x,y,w,h] of frame?.particles ?? []) {
            c.fillStyle = kind === 'rock' ? '#ffaa68' : '#67ffdb';
            c.fillRect(x,y,w,h);
        }
        if (!effect) return;
        const t = (clock-effect.time)/360;
        if (t < 0 || t >= 1) return;
        c.globalAlpha = 1-t;
        c.strokeStyle = effect.hit ? '#ff9c6d' : '#91ffe9';
        c.lineWidth = 2;
        c.beginPath();
        c.arc(effect.x,323,14+38*t,0,Math.PI*2);
        c.stroke();
        c.globalAlpha = 1;
    };
}
