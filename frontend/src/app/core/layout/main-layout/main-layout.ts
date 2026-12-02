import { Component } from '@angular/core';
import { RouterOutlet, RouterLink, RouterLinkActive, Router } from '@angular/router';
import { CommonModule } from '@angular/common';
import { AuthService } from '../../services/auth.service';
import packageJson from '../../../../../package.json';

@Component({
  selector: 'app-main-layout',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, CommonModule],
  template: `
    <div class="flex min-h-screen">
      <!-- Sidebar -->
      <aside class="w-64 bg-surface-0 dark:bg-surface-900 border-r border-surface-200 dark:border-surface-700 p-4 flex flex-col">
        <div class="flex flex-col gap-1 mb-8 px-2">
            <div class="flex items-center gap-2">
                <img src="/assets/logo-horizontal.png" alt="OpenShort Logo" class="h-8 w-auto mix-blend-multiply dark:mix-blend-normal" />
            </div>
            <span class="text-xs text-surface-500 dark:text-surface-400">v{{version}}</span>
        </div>
        
        <nav class="flex-1 flex flex-col gap-2">
            <a routerLink="/dashboard" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-home" aria-hidden="true"></i>
                <span class="font-medium">Dashboard</span>
            </a>
            <a routerLink="/links" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-link" aria-hidden="true"></i>
                <span class="font-medium">Links</span>
            </a>
             <a routerLink="/domains" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-world" aria-hidden="true"></i>
                <span class="font-medium">Domains</span>
            </a>
             <a routerLink="/users" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-users" aria-hidden="true"></i>
                <span class="font-medium">Users</span>
            </a>
             <a routerLink="/security" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-lock" aria-hidden="true"></i>
                <span class="font-medium">Security</span>
            </a>
             <a routerLink="/settings" routerLinkActive="!bg-primary-50 dark:!bg-primary-900/20 !text-primary-700 dark:!text-primary-400" ariaCurrentWhenActive="page" 
               class="p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-settings" aria-hidden="true"></i>
                <span class="font-medium">Settings</span>
            </a>
             <button 
                (click)="logout()"
                class="w-full text-left p-3 rounded-lg flex items-center gap-3 text-surface-600 dark:text-surface-400 hover:bg-surface-100 dark:hover:bg-surface-800 transition-colors">
                <i class="ti ti-logout" aria-hidden="true"></i>
                <span class="font-medium">Logout</span>
            </button>
        </nav>

        <div class="mt-6 border-t border-dashed border-surface-200 pt-4 dark:border-surface-700">
          <a [href]="websiteUrl"
             target="_blank"
             rel="noreferrer"
             class="group flex items-center justify-between rounded-lg border border-surface-200 bg-surface-50 px-3 py-3 text-sm text-surface-600 transition-colors hover:border-primary-300 hover:bg-primary-50 hover:text-primary-700 dark:border-surface-700 dark:bg-surface-800/60 dark:text-surface-300 dark:hover:border-primary-700 dark:hover:bg-primary-900/20 dark:hover:text-primary-300">
              <span class="flex items-center gap-3">
                  <i class="ti ti-world text-base" aria-hidden="true"></i>
                  <span>
                      <span class="block font-medium">Visit OpenShort.tech</span>
                      <span class="block text-xs text-surface-500 group-hover:text-primary-700 dark:text-surface-400 dark:group-hover:text-primary-300">External link</span>
                  </span>
              </span>
              <i class="ti ti-external-link text-sm opacity-70" aria-hidden="true"></i>
          </a>
        </div>
      </aside>

      <!-- Main Content -->
      <main class="flex-1 p-8">
        <router-outlet></router-outlet>
      </main>
    </div>
  `
})
export class MainLayoutComponent {
  version = packageJson.version;
  websiteUrl = 'https://openshort.tech';

  constructor(
    private authService: AuthService,
    private router: Router
  ) { }

  logout() {
    this.authService.logout();
    this.router.navigate(['/login']);
  }
}
