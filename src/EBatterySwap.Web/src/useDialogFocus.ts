import {useEffect,useRef} from 'react';

export function useDialogFocus(open:boolean,onClose:()=>void){
 const ref=useRef<HTMLElement>(null),close=useRef(onClose);close.current=onClose;
 useEffect(()=>{
  if(!open||!ref.current)return;
  const root=ref.current,previous=document.activeElement as HTMLElement|null,overflow=document.body.style.overflow;
  const targets=()=>Array.from(root.querySelectorAll<HTMLElement>('button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),a[href],[tabindex="0"]')).filter(el=>el.offsetParent!==null);
  document.body.style.overflow='hidden';(targets()[0]??root).focus();
  const keydown=(event:KeyboardEvent)=>{
   if(event.key==='Escape'){event.preventDefault();event.stopPropagation();close.current();}
   if(event.key!=='Tab')return;
   const items=targets(),first=items[0],last=items.at(-1);
   if(!first){event.preventDefault();root.focus();}
   else if(event.shiftKey&&(document.activeElement===first||document.activeElement===root)){event.preventDefault();last?.focus();}
   else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}
  };
  root.addEventListener('keydown',keydown);
  return()=>{root.removeEventListener('keydown',keydown);document.body.style.overflow=overflow;if(previous?.isConnected)previous.focus();};
 },[open]);
 return ref;
}
