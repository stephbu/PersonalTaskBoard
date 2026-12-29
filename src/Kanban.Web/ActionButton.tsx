import type {ButtonHTMLAttributes} from "react";
import {Icon,type IconName} from "./Icon";

type Props=Omit<ButtonHTMLAttributes<HTMLButtonElement>,"children"|"aria-label"|"title">&{label:string;icon:IconName};

export function ActionButton({label,icon,className="",type="button",...props}:Props){
 return <button {...props} type={type} className={`action-button ${className}`} title={label} aria-label={label}>
   <Icon name={icon}/><span className="action-label">{label}</span>
 </button>;
}
