import { Routes } from '@angular/router';

/** The design's left nav, in its order, plus the wall panel — which renders without the nav at all. */
export const routes: Routes = [
  {
    path: '',
    title: 'Overview · Boondock',
    loadComponent: () => import('./screens/overview/overview').then((m) => m.OverviewScreen),
  },
  {
    path: 'phone',
    title: 'Phone view · Boondock',
    loadComponent: () => import('./screens/phone/phone').then((m) => m.PhoneScreen),
  },
  {
    path: 'panel',
    title: 'Wall panel · Boondock',
    loadComponent: () => import('./screens/panel/panel').then((m) => m.PanelScreen),
  },
  {
    path: 'power',
    title: 'Power · Boondock',
    loadComponent: () => import('./screens/power/power').then((m) => m.PowerScreen),
  },
  {
    path: 'generator',
    title: 'Generator · Boondock',
    loadComponent: () => import('./screens/generator/generator').then((m) => m.GeneratorScreen),
  },
  {
    path: 'temperatures',
    title: 'Temperatures · Boondock',
    loadComponent: () => import('./screens/temperatures/temperatures').then((m) => m.TemperaturesScreen),
  },
  {
    path: 'freeze',
    title: 'Freeze protection · Boondock',
    loadComponent: () => import('./screens/freeze/freeze').then((m) => m.FreezeScreen),
  },
  {
    path: 'heater-fuel',
    title: 'Heater fuel · Boondock',
    loadComponent: () => import('./screens/heater-fuel/heater-fuel').then((m) => m.HeaterFuelScreen),
  },
  {
    path: 'diesel-heater',
    title: 'Diesel heater · Boondock',
    loadComponent: () => import('./screens/diesel-heater/diesel-heater').then((m) => m.DieselHeaterScreen),
  },
  {
    path: 'health',
    title: 'System health · Boondock',
    loadComponent: () => import('./screens/health/health').then((m) => m.HealthScreen),
  },
  { path: '**', redirectTo: '' },
];
