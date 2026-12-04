import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { ActivatedRoute, Route, RouterLink } from '@angular/router';

interface PageLink {
  url: string;
  label: string;
}

@Component({
  selector: 'app-page-placeholder',
  imports: [MatButtonModule, RouterLink],
  template: `
    <section class="page-panel" aria-labelledby="page-title">
      <h1 id="page-title">{{ title }}</h1>
      <p>{{ message }}</p>
      @if (link) {
        <a mat-stroked-button [routerLink]="link.url">{{ link.label }}</a>
      }
    </section>
  `,
})
export class PagePlaceholder {
  private readonly data = inject(ActivatedRoute).snapshot.data;
  protected readonly title = this.data['title'] as string;
  protected readonly message = this.data['message'] as string;
  protected readonly link = this.data['link'] as PageLink | undefined;
}

export function placeholderRoute(
  path: string,
  title: string,
  message = 'This feature is not implemented yet.',
  link?: PageLink,
): Route {
  return {
    path,
    title: `${title} | DealDrop`,
    component: PagePlaceholder,
    data: { title, message, link },
  };
}
