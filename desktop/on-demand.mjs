import { access, readFile, rename, unlink } from 'node:fs/promises';
import path from 'node:path';
import { randomUUID } from 'node:crypto';

const publicActions = new Set(['status','preview','enroll','start','stop','recheck','repair','login-on','login-off','demand-on','demand-off','daily-on','daily-off','begin-session','end-session','safe-session']);
export async function takeSessionIntent(home, now=Date.now()) {
  const filename=path.join(home,'session-intent.json');
  const claimed=filename+'.'+randomUUID();
  try { await rename(filename,claimed); } catch(error) { if(error.code==='ENOENT')return null; throw error; }
  try {
    const value=JSON.parse(await readFile(claimed,'utf8'));
    return ['begin','safe','end'].includes(value.action) && Number.isFinite(value.at) && value.at<=now+3000 && now-value.at<=90000 ? value.action : null;
  } finally { await unlink(claimed).catch(()=>{}); }
}
export function createOnDemandSession({home,native,protect,now=Date.now}) {
  const exists=async name=>Boolean(home && await access(path.join(home,name)).then(()=>true,()=>false));
  const enabled=()=>exists('on-demand.enabled');
  const leased=()=>exists('route-session.json');
  let phase='idle', detail='', pendingOpen=0, started=0, timer, ticking=false, closing=false, tail=Promise.resolve();
  const exclusive=fn=>{const next=tail.then(fn);tail=next.catch(()=>{});return next;};
  const op=action=>native({action});
  async function restore({shutdown=false}={}) {
    pendingOpen=0;
    if(!await leased()) {phase='idle';return;}
    phase='restoring';
    try {
      await op('hold-desktop');
      await op('stop');
      if(!shutdown) await protect(false);
      await op('route-restore');
      phase='idle'; detail='';
    }catch(error){phase='restore-failed';detail=error.message;throw error;}
  }
  async function begin(open=false) {
    if(closing || !await enabled()) throw new Error('请先启用按需使用。');
    if(open)pendingOpen=now()+90000;
    if(phase==='active' && await leased()){
      if(open){
        if((await op('presence')).running){pendingOpen=0;return {ok:true};}
        started=now();
        try{await op('recheck');}catch(error){pendingOpen=0;throw error;}
      }
      return {ok:true};
    }
    if(phase==='restore-failed')throw new Error('请先重试恢复上一次网络。');
    phase='preparing'; detail=''; started=now();
    try{
      await op('route-prepare');
      await protect(true);
      await op('recheck');
      phase='active';
      return {ok:true};
    }catch(error){
      pendingOpen=0;
      try{await restore();}catch(undo){detail=error.message+'；'+undo.message;throw new Error(detail);}
      phase='idle';detail=error.message;throw error;
    }
  }
  async function tick(){
    if(ticking||closing||!await enabled())return;
    ticking=true;
    try {
      const intent=await takeSessionIntent(home,now());
      if(intent)await exclusive(async()=>{
        if(intent==='end'){if(phase==='active' && !(await op('presence')).running)await restore();}
        else await begin(intent==='safe');
      });
      if(pendingOpen)await exclusive(async()=>{
        if(!pendingOpen || closing)return;
        if(now()>pendingOpen){pendingOpen=0;detail='等待网络核验超时，请再次点击安全打开。';return;}
        const snapshot=JSON.parse(await readFile(path.join(home,'status.json'),'utf8').catch(()=>'{}'));
        if(phase==='active' && snapshot.state==='ready' && Date.parse(snapshot.lastExitUtc)>=started && Date.parse(snapshot.lastDnsUtc)>=started && Math.abs(now()-Date.parse(snapshot.utc))<8500) {
          pendingOpen=0; await op('safe-execute');
        }
      });
    }catch(error){detail=error.message;}finally{ticking=false;}
  }
  async function startup(){
    if(!await enabled())return false;
    await exclusive(async()=>{
      const intent=await takeSessionIntent(home,now());
      // Opening the dashboard is observational. Only an explicit session intent prepares a route.
      if(intent==='safe'||intent==='begin')await begin(intent==='safe');
      else if(await leased())await restore();
    }).catch(error=>{detail=error.message;});
    return true;
  }
  async function command(body){
    if(!publicActions.has(body?.action))throw new Error('未知桌面守护操作。');
    if(body.action==='status')return {...await op('status'),sessionPhase:phase,sessionMessage:detail,safeOpening:Boolean(pendingOpen)};
    return exclusive(async()=>{
      const action=body.action;
      if(action==='demand-on'||action==='demand-off'){
        if(action==='demand-on' && !await enabled() && (await op('status')).active){
          if((await op('presence')).running)throw new Error('请先手动退出桌面版，再切换使用模式。');
          await op('stop');
        }
        return op(action);
      }
      if(await enabled()){
        if(['start','begin-session','safe-session'].includes(action))return begin(action==='safe-session');
        if(['stop','end-session'].includes(action)){await restore();return {ok:true};}
        if(action==='login-on')throw new Error('按需模式在登录时只监听桌面版的打开事件。');
        if(action==='repair')throw new Error('临时网络会话中请使用复检。更改持久云梯配置前，请结束本次使用并关闭按需模式。');
        if(action==='recheck' && !await leased())return begin();
        if(action==='enroll' && await leased())throw new Error('请先结束本次使用，再替换基线。');
      }else if(['begin-session','end-session','safe-session'].includes(action))throw new Error('请先启用按需使用。');
      return native(body);
    });
  }
  async function beforeQuit(){
    closing=true;pendingOpen=0;
    if(timer)clearInterval(timer);
    await exclusive(async()=>{
      if(await enabled() && await leased()){
        await op('hold-desktop');await op('stop');
      }
    });
  }
  return { command, startup, beforeQuit,
    startListening(){if(home && !timer){timer=setInterval(tick,900);timer.unref();}},
    async afterHostRestore(){if(await enabled() && await leased())await exclusive(()=>restore({shutdown:true}));},
    tick };
}
