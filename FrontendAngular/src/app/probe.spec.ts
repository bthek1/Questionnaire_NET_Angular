import { Component } from '@angular/core'
import { TestBed } from '@angular/core/testing'
import { LucideStar } from '@lucide/angular'

@Component({ imports: [LucideStar], template: `<svg lucideStar class="h-5 w-5"></svg>` })
class Host {}

it('renders a lucide icon', () => {
  const f = TestBed.createComponent(Host)
  f.detectChanges()
  expect(f.nativeElement.innerHTML).toContain('svg')
}, 5000)
