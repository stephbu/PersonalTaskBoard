const paths = {
  volume:"M3 9h4l5-5v16l-5-5H3z M16 8q5 4 0 8 M19 5q8 7 0 14",
  volumeOff:"M3 9h4l5-5v16l-5-5H3z M16 9l6 6 M22 9l-6 6",
  grip:"M9 5h.8M15 5h.8M9 12h.8M15 12h.8M9 19h.8M15 19h.8",
  copy:"M9 9h12v12H9z M15 6V3H3v12h3",
  history:"M3 5v6h6 M3 11a9 9 0 1 1 2 7 M12 7v5l4 2",
  warning:"M12 3 2 21h20Z M12 10v4m0 3v.2",
  error:"M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0 M12 7v6m0 4v.1",
  info:"M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0 M12 11v6m0-10v.1",
  board:"M3 4h18v16H3z M9 4v10 M15 4v13",
  boardSetup:"M21 11V4H3v16h8 M9 4v9 M15 4v7 M13 18l5-5 2 2-5 5-3 1z",
  edit:"M4 16 17 3l4 4L8 20l-5 1z M14 6l4 4",
  plus:"M12 5v14 M5 12h14",
  refresh:"M20 10a8 8 0 1 0-1 7 M20 4v6h-6",
  settings:"M19.2 9.6 21.9 10.5 21.9 13.5 19.2 14.4 18.8 15.4 20.0 17.9 17.9 20.0 15.4 18.8 14.4 19.2 13.5 21.9 10.5 21.9 9.6 19.2 8.6 18.8 6.1 20.0 4.0 17.9 5.2 15.4 4.8 14.4 2.1 13.5 2.1 10.5 4.8 9.6 5.2 8.6 4.0 6.1 6.1 4.0 8.6 5.2 9.6 4.8 10.5 2.1 13.5 2.1 14.4 4.8 15.4 5.2 17.9 4.0 20.0 6.1 18.8 8.6Z M15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0",
  eyeOff:"M3 3l18 18 M9 5q7-2 13 7l-3 4 M5 8l-3 4q6 9 14 6 M9 9a4 4 0 0 0 6 6",
  eye:"M2 12Q12-3 22 12 12 27 2 12Z M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0",
  search:"M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0 M15 15l6 6",
  close:"M6 6l12 12 M18 6 6 18",
  up:"M12 20V4 M5 11l7-7 7 7",
  down:"M12 4v16 M5 13l7 7 7-7",
  left:"M15 5l-7 7 7 7",
  right:"M9 5l7 7-7 7",
  check:"M4 12l5 5L20 6",
  trash:"M3 6h18 M9 6V3h6v3 M6 6l1 15h10l1-15 M10 10v7 M14 10v7",
  move:"M3 12h17m-7-7 7 7-7 7",
  user:"M18 21v-3a6 6 0 0 0-12 0v3 M16 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0",
  users:"M16 21v-3a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v3 M13 3a4 4 0 0 1 0 8 M22 21v-3a4 4 0 0 0-3-3 M12 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0",
  userPlus:"M15 21v-3a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v3 M12 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0 M19 7v8 M15 11h8",
  userMinus:"M15 21v-3a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v3 M12 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0 M16 11h7",
  agent:"M5 7h14v13H5z M12 3v4 M9 12h.1 M15 12h.1 M9 16h6 M2 11v5 M22 11v5",
  key:"M14 10a6 6 0 1 1-2-4 M12 12l9-9 M17 7l3 3 M19 5l3 3",
  mail:"M3 5h18v14H3z M3 5l9 8 9-8",
  pending:"M12 3a9 9 0 1 1-9 9 9 9 0 0 1 9-9 M12 7v5l3 2",
  lock:"M5 10h14v11H5z M8 10V7a4 4 0 0 1 8 0v3",
  unlock:"M5 10h14v11H5z M8 10V7a4 4 0 0 1 8-1",
  labels:"M3 5h18 M7 5v14 M3 19h8 M14 11h7 M14 15h7 M14 19h7"
};
export type IconName=keyof typeof paths;
export function Icon({name}:{name:IconName}){
  return <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d={paths[name]}/>
  </svg>;
}
